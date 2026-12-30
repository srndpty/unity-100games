#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードから送り、確かめたい処理をテスト側から呼ばない（013）。最初のシードは固定、保存領域はメモリ上。
    /// </summary>
    public sealed class HidamariSceneTests
    {
        private const string SceneName = "Hidamari";

        private static readonly Dictionary<InputButton, Key> Keys = new()
        {
            [InputButton.Up] = Key.UpArrow,
            [InputButton.Right] = Key.RightArrow,
            [InputButton.Down] = Key.DownArrow,
            [InputButton.Left] = Key.LeftArrow,
            [InputButton.Use] = Key.Space,
            [InputButton.Confirm] = Key.Enter,
            [InputButton.Cancel] = Key.Escape,
            [InputButton.ToolHoe] = Key.Digit1,
            [InputButton.ToolCan] = Key.Digit2,
            [InputButton.ToolSeeds] = Key.Digit3,
            [InputButton.PrevSeed] = Key.Q,
            [InputButton.NextSeed] = Key.E,
        };

        private TestKeyboard _keyboard = null!;
        private HidamariSettings _settings = null!;
        private MemorySaveStore _store = null!;
        private HidamariGame _game = null!;
        private readonly HashSet<Key> _held = new();
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HidamariSettings>();
            _store = new MemorySaveStore();
            HidamariGame.SetOverridesForTests(3, _settings, _store);
            _quits = 0;
            HidamariGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _held.Clear();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HidamariGame.SetOverridesForTests(null, null, null);
            HidamariGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HidamariGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private FarmFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private string Text(string name) => Hud.Q<Label>(name).text;

        /// <summary>体力のゲージの長さ（%）。</summary>
        private float EnergyFill() => Hud.Q("energy-fill").style.width.value.value;

        /// <summary>キーを 1 回押して離し、1 Tick 進める。</summary>
        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            _game.Render();
            yield return null;
        }

        /// <summary>今のキーの状態のまま、1 フレームごとに 1 Tick ずつ進める。</summary>
        private IEnumerator Ticks(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                yield return null;
                Flow.StepTicks(1);
            }

            _game.Render();
            yield return null;
        }

        /// <summary>意図を仮想キーボードのキーの状態に変える（押下・解放を順に積む。同じフレームに押して離すと両方届く）。</summary>
        private void SendAsKeys(Intent intent)
        {
            var key = Keys[intent.Button];
            if (intent.Pressed) { _held.Add(key); }
            else { _held.Remove(key); }
            _keyboard.Hold(new List<Key>(_held).ToArray());
        }

        /// <summary>操縦役の意図を仮想キーボードで送りながら、条件が成り立つまで 1 フレーム 1 Tick で進める。</summary>
        private IEnumerator RunPilot(Autopilot pilot, Func<bool> done, int maxTicks = 60_000)
        {
            for (var i = 0; i < maxTicks; i++)
            {
                if (done()) { break; }
                pilot.Drive(Flow, SendAsKeys);
                yield return null;
                Flow.StepTicks(1);
            }

            Assert.That(done(), Is.True, $"条件に届かない（{Flow.Screen}、{Flow.State?.Day} 日目）");
            _held.Clear();
            _keyboard.Hold();
            yield return null;
            _game.Render();
            yield return null;
        }

        /// <summary>矢印キーで (x, y) まで歩き、dir を向く。</summary>
        private IEnumerator GoFace(int x, int y, Dir dir)
        {
            for (var guard = 0; guard < 3000; guard++)
            {
                var f = Flow.State!.Farmer;
                if (f.StepLeft == 0 && f.X == x && f.Y == y)
                {
                    if (_held.Count > 0) { Hold(null); }
                    else if (f.Facing == dir) { break; }
                    else { Hold(dir); }
                }
                else if (f.StepLeft <= 1)
                {
                    Hold(f.X == x && f.Y == y ? null : Next(f.X, f.Y, x, y));
                }

                yield return null;
                Flow.StepTicks(1);
            }

            Hold(null);
            yield return null;
            _game.Render();
            Assert.That((Flow.State!.Farmer.X, Flow.State.Farmer.Y, Flow.State.Farmer.Facing), Is.EqualTo((x, y, dir)));
        }

        private void Hold(Dir? dir)
        {
            _held.Clear();
            if (dir != null) { _held.Add(Keys[(InputButton)(int)dir.Value]); }
            _keyboard.Hold(new List<Key>(_held).ToArray());
        }

        private static Dir Next(int fx, int fy, int tx, int ty)
        {
            var dist = new int[FarmMap.Width * FarmMap.Height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var q = new Queue<(int x, int y)>();
            dist[FarmMap.Index(tx, ty)] = 0;
            q.Enqueue((tx, ty));
            while (q.Count > 0)
            {
                var (x, y) = q.Dequeue();
                for (var d = 0; d < 4; d++)
                {
                    int nx = x + FarmMap.Dx((Dir)d), ny = y + FarmMap.Dy((Dir)d);
                    if (!FarmMap.Walkable(nx, ny) || dist[FarmMap.Index(nx, ny)] >= 0) { continue; }
                    dist[FarmMap.Index(nx, ny)] = dist[FarmMap.Index(x, y)] + 1;
                    q.Enqueue((nx, ny));
                }
            }

            var here = dist[FarmMap.Index(fx, fy)];
            for (var d = 0; d < 4; d++)
            {
                int nx = fx + FarmMap.Dx((Dir)d), ny = fy + FarmMap.Dy((Dir)d);
                if (FarmMap.Walkable(nx, ny) && dist[FarmMap.Index(nx, ny)] == here - 1) { return (Dir)d; }
            }

            throw new InvalidOperationException("道がない");
        }

        private int Slot(int x, int y)
        {
            var list = HidamariStage.FieldIndices;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == FarmMap.Index(x, y)) { return i; }
            }

            throw new InvalidOperationException($"({x}, {y}) は畑ではない");
        }

        private IEnumerator StartFarm()
        {
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
        }

        [UnityTest]
        public IEnumerator Stageは生成と同じ配置でタイトルは何も植えていない畑を描く()
        {
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(Visible("bottom"), Is.False);
            foreach (var soil in _game.Stage.Soils) { Assert.That(soil.enabled, Is.False); }
            foreach (var crop in _game.Stage.Crops) { Assert.That(crop.enabled, Is.False); }
            Assert.That(_game.Stage.FarmerRenderer.transform.localPosition, Is.EqualTo(StageLayout.World(FarmMap.StartX, FarmMap.StartY)));
            Assert.That(_game.Stage.Cursor.enabled, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 短く押すと向くだけで押し続けると歩き離すと止まる()
        {
            yield return StartFarm();
            var f = Flow.State!.Farmer;
            var x = f.X;
            _keyboard.Hold(Key.D);
            yield return Ticks(2);
            _keyboard.Hold();
            yield return Ticks(20);
            Assert.That(f.Facing, Is.EqualTo(Dir.Right), "短く押すと向く");
            Assert.That(f.X, Is.EqualTo(x), "向くだけで歩かない");
            Assert.That(_game.Stage.FarmerRenderer.sprite, Is.EqualTo(_game.Stage.FarmerSprite(Dir.Right)));

            _keyboard.Hold(Key.D);
            yield return Ticks(30);
            Assert.That(f.X, Is.GreaterThan(x + 1), "押し続けると歩く");
            _keyboard.Hold();
            yield return Ticks(20);
            var stopped = f.X;
            yield return Ticks(20);
            Assert.That(f.X, Is.EqualTo(stopped), "離すと止まる");
            Assert.That(_game.Stage.FarmerRenderer.transform.localPosition, Is.EqualTo(StageLayout.World(f.X, f.Y)));
        }

        [UnityTest]
        public IEnumerator 種を買って耕し種をまき水をやり寝ると翌朝に育った姿になる()
        {
            yield return StartFarm();
            yield return GoFace(16, 3, Dir.Right);
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Shop));
            Assert.That(Visible("shop"), Is.True);
            var tick = Flow.State!.Tick;
            yield return Press(Key.Space);
            Assert.That(Flow.State.SeedCount(0), Is.EqualTo(1));
            Assert.That(Flow.State.Tick, Is.EqualTo(tick), "店の間は Tick が止まる");
            yield return Press(Key.Escape);
            Assert.That(Visible("shop"), Is.False);

            yield return GoFace(8, 3, Dir.Up);
            var slot = Slot(8, 2);
            yield return Press(Key.Digit1);
            yield return Press(Key.Space);
            Assert.That(_game.Stage.Soils[slot].enabled, Is.True, "耕すと土が出る");
            Assert.That(_game.Stage.Soils[slot].sprite, Is.EqualTo(_game.Stage.TilledSprite));
            yield return Press(Key.Digit3);
            yield return Press(Key.Space);
            Assert.That(_game.Stage.Crops[slot].enabled, Is.True);
            Assert.That(_game.Stage.Crops[slot].sprite, Is.EqualTo(_game.Stage.CropSprite(0, 0)));
            yield return Press(Key.Digit2);
            yield return Press(Key.Space);
            Assert.That(_game.Stage.Soils[slot].sprite, Is.EqualTo(_game.Stage.WetSprite));
            StringAssert.Contains("水あり", Text("target"));

            yield return GoFace(DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            yield return Press(Key.Space);
            Assert.That(Visible("night"), Is.True);
            StringAssert.Contains("1 日目の夜", Text("night-title"));
            StringAssert.Contains("1 マス", Text("night-body"));
            Assert.That(_store.Content, Is.Not.Null, "朝にセーブする");
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Visible("night"), Is.False);
            Assert.That(_game.Stage.Crops[slot].sprite, Is.EqualTo(_game.Stage.CropSprite(0, HidamariStage.StageOf(Flow.State.PlotAt(8, 2), Flow.Rules))));
            Assert.That(Flow.State.PlotAt(8, 2).Growth, Is.EqualTo(1));
            StringAssert.Contains("2 日目", Text("day"));
        }

        [UnityTest]
        public IEnumerator 操縦役が仮想キーボードで7日を終えて結果からもう一度遊べる()
        {
            yield return RunPilot(new Autopilot(), () => Flow.Screen == FlowScreen.Result);
            Assert.That(Visible("result"), Is.True);
            var s = Flow.State!;
            Assert.That(s.Finished, Is.True);
            StringAssert.Contains(s.Succeeded ? "目標達成" : "届かず", Text("outcome"));
            StringAssert.Contains(HidamariHud.Gold(s.Money), Text("detail"));
            Assert.That(_store.Content, Is.Null, "終わったらセーブを消す");
            var seed = s.Seed;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Flow.State!.Seed, Is.Not.EqualTo(seed));
            Assert.That(Visible("guide"), Is.True, "1 日目の手順");
            foreach (var soil in _game.Stage.Soils) { Assert.That(soil.enabled, Is.False); }
        }

        [UnityTest]
        public IEnumerator セーブしてタイトルへ戻り続きから読むと畑とHUDが同じになる()
        {
            yield return RunPilot(new Autopilot(), () => Flow.Screen == FlowScreen.Farm && Flow.State!.Day >= 2 && Flow.State.Farmer.StepLeft == 0 && Flow.State.Energy < Flow.Rules.MaxEnergy - 5);
            var soils = new List<(bool, Sprite)>();
            var crops = new List<(bool, Sprite)>();
            foreach (var r in _game.Stage.Soils) { soils.Add((r.enabled, r.sprite)); }
            foreach (var r in _game.Stage.Crops) { crops.Add((r.enabled, r.sprite)); }
            var day = Text("day");
            var money = Text("money");
            var energy = Text("energy");
            var fill = EnergyFill();
            Assert.That(fill, Is.EqualTo(HidamariHud.EnergyPercent(Flow.State!.Energy, Flow.Rules.MaxEnergy)).Within(0.001f));
            Assert.That(fill, Is.LessThan(100f), "使った体力の分だけゲージが短い");
            var hash = Flow.State!.Hash();

            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            foreach (var soil in _game.Stage.Soils) { Assert.That(soil.enabled, Is.False, "タイトルは何も植えていない畑"); }
            Assert.That(Text("title-row-1-label"), Is.EqualTo("続きから"));

            yield return Press(Key.DownArrow);
            _keyboard.Hold(Key.Enter);
            yield return null;
            Flow.FlushIntents(); // Tick を進めずに比べる
            _keyboard.Hold();
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Flow.State!.Hash(), Is.EqualTo(hash));
            for (var i = 0; i < soils.Count; i++)
            {
                Assert.That((_game.Stage.Soils[i].enabled, _game.Stage.Soils[i].sprite), Is.EqualTo(soils[i]), $"土 {i}");
                Assert.That((_game.Stage.Crops[i].enabled, _game.Stage.Crops[i].sprite), Is.EqualTo(crops[i]), $"作物 {i}");
            }

            Assert.That(Text("day"), Is.EqualTo(day));
            Assert.That(Text("money"), Is.EqualTo(money));
            Assert.That(Text("energy"), Is.EqualTo(energy));
            Assert.That(EnergyFill(), Is.EqualTo(fill).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator 歩いている途中に使うを押すと着いたマスで使いゲージが減る()
        {
            yield return StartFarm();
            Assert.That(EnergyFill(), Is.EqualTo(100f).Within(0.001f));
            yield return GoFace(6, 5, Dir.Right);
            Assert.That(Flow.State!.Tool, Is.EqualTo(Tool.Hoe));
            Hold(Dir.Right);
            yield return Ticks(1);
            Hold(null);
            var f = Flow.State!.Farmer;
            Assert.That((f.X, f.StepLeft > 1), Is.EqualTo((7, true)), "(7, 5) へ歩いている途中");
            yield return Press(Key.Space);
            Assert.That(Flow.State!.Farmer.UseQueued, Is.True, "途中の「使う」は先行入力になる");
            Assert.That(Flow.State.PlotAt(8, 5).Tilled, Is.False);
            var soil = SoilAt(8, 5);
            Assert.That(soil.enabled, Is.False);

            yield return Ticks(Flow.Rules.StepTicks);
            Assert.That(Flow.State!.Farmer.StepLeft, Is.Zero);
            Assert.That(Flow.State.PlotAt(8, 5).Tilled, Is.True, "着いたら向いている畑を耕す");
            Assert.That(soil.enabled, Is.True);
            Assert.That(Flow.State.Energy, Is.EqualTo(Flow.Rules.MaxEnergy - Flow.Rules.TillCost));
            Assert.That(EnergyFill(), Is.EqualTo(HidamariHud.EnergyPercent(Flow.State.Energy, Flow.Rules.MaxEnergy)).Within(0.001f));
            Assert.That(Text("energy"), Is.EqualTo(Flow.State.Energy.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        private SpriteRenderer SoilAt(int x, int y)
        {
            var index = FarmMap.Index(x, y);
            for (var i = 0; i < HidamariStage.FieldIndices.Count; i++)
            {
                if (HidamariStage.FieldIndices[i] == index) { return _game.Stage.Soils[i]; }
            }

            throw new InvalidOperationException($"({x}, {y}) は畑ではありません");
        }

        [UnityTest]
        public IEnumerator フォーカスを失うと一時停止し戻っても手で再開する()
        {
            yield return StartFarm();
            _keyboard.Hold(Key.DownArrow);
            yield return Ticks(3);
            _game.SendMessage("OnApplicationFocus", false);
            _game.Render();
            yield return null;
            Assert.That(Visible("pause"), Is.True);
            var tick = Flow.State!.Tick;
            yield return Ticks(20);
            _game.SendMessage("OnApplicationFocus", true);
            yield return Ticks(5);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Flow.State.Tick, Is.EqualTo(tick), "止まっている");
            _keyboard.Hold();
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Flow.HeldDir, Is.EqualTo(Farmer.NoDir), "押していたキーは押し直す");
        }

        [UnityTest]
        public IEnumerator 拒否した操作は理由を下の帯に出す()
        {
            yield return StartFarm();
            yield return GoFace(8, 3, Dir.Up);
            yield return Press(Key.Digit2);
            yield return Press(Key.Space);
            Assert.That(Text("notice"), Is.EqualTo(FarmFlow.RejectText(Reject.NotTilled)));
            Assert.That(Flow.State!.PlotAt(8, 2).Watered, Is.False);
        }

        /// <summary>シーンの試合と同じ規則で作った、2 日目の朝のセーブ。</summary>
        private string MorningSave()
        {
            var store = new MemorySaveStore();
            var flow = new FarmFlow(_settings.ToConfig(), store, 77, _settings.ToFlowSettings());
            var pilot = new Autopilot();
            for (var i = 0; i < 20_000 && flow.Screen != FlowScreen.Night; i++)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            Assert.That(flow.State!.Day, Is.EqualTo(2));
            return store.Content!;
        }

        private const string LongReason = "The process cannot access the file 'C:\\Users\\someone\\AppData\\LocalLow\\Games100\\061 Farming\\とても長い名前のフォルダ\\hidamari-save.txt' because it is being used by another process. 別のプロセスがファイルを使っているため、このファイルを開けません。しばらく待ってからもう一度試してください。";

        private void AssertInside(string name, string container)
        {
            var inner = Hud.Q(name).worldBound;
            var outer = Hud.Q(container).worldBound;
            Assert.That(inner.width > 1f && inner.height > 1f, Is.True, $"{name} が潰れている {inner}");
            Assert.That(
                inner.xMin >= outer.xMin - 1f && inner.xMax <= outer.xMax + 1f && inner.yMin >= outer.yMin - 1f && inner.yMax <= outer.yMax + 1f,
                Is.True,
                $"{name} {inner} が {container} {outer} からはみ出す");
        }

        [UnityTest]
        public IEnumerator 既存のセーブがあるとはじめからは確かめて長押しと連打では上書きしない()
        {
            var save = MorningSave();
            _store.Content = save;
            yield return LoadScene();
            _keyboard.Hold(Key.Enter);
            yield return Ticks(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Ticks(60);
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((FlowScreen.Confirm, FarmFlow.ConfirmNo)), "押したままでは決まらない");
            _keyboard.Hold();
            yield return null;
            Assert.That(Visible("confirm") && !Visible("title"), Is.True);
            StringAssert.Contains("2 日目", Text("confirm-question"));
            Assert.That((Text("confirm-row-0-cursor"), Text("confirm-row-0-label"), Text("confirm-row-1-label")), Is.EqualTo(("▶", "やめる", "置き換えて、はじめから")));
            for (var i = 0; i < 10; i++) { yield return Press(i % 2 == 0 ? Key.Space : Key.Enter); }
            Assert.That((Flow.State, _store.Content), Is.EqualTo(((FarmState?)null, save)));

            // 同じフレームに押しても、確認の先へ進まない
            while (Flow.Screen != FlowScreen.Title) { yield return Press(Key.Escape); }
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold(Key.Enter, Key.DownArrow);
            _keyboard.Hold(Key.Enter, Key.DownArrow, Key.Space);
            yield return Ticks(1);
            _keyboard.Hold();
            yield return null;
            Assert.That((Flow.Screen, Flow.MenuCursor, _store.Content), Is.EqualTo((FlowScreen.Confirm, FarmFlow.ConfirmNo, save)));

            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Visible("confirm"), Is.False);
            Assert.That(_store.Content, Is.Not.EqualTo(save));
        }

        /// <summary>製品と同じ時計で進める。確認を閉じた直後の Esc で農場へ戻らない。</summary>
        [UnityTest]
        public IEnumerator 実時間でも確認を閉じた直後の操作は次の画面で効かない()
        {
            _store.Content = MorningSave();
            yield return LoadScene();
            Time.timeScale = 1f;
            yield return _keyboard.Tap(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return _keyboard.Tap(Key.Escape);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm), "開いた直後");
            yield return new WaitForSecondsRealtime((float)FarmFlow.ConfirmGuardSeconds + 0.1f);
            yield return _keyboard.Tap(Key.Escape);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return _keyboard.Tap(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "閉じた直後");
        }

        [UnityTest]
        public IEnumerator 保存できない理由は長くても画面に収まり成功したら消える()
        {
            var save = MorningSave();
            _store.Content = save;
            _store.ReadFailure = LongReason;
            yield return LoadScene();
            yield return null;
            StringAssert.Contains(LongReason, Text("title-notice"));
            AssertInside("title-notice", "title");
            AssertInside("title-hint", "title");

            yield return StartFarm();
            yield return null;
            AssertInside("notice", "bottom");
            AssertInside("hint", "bottom");
            Assert.That(Hud.Q("notice").worldBound.xMin, Is.GreaterThanOrEqualTo(Hud.Q("target").worldBound.xMax - 1f), "対象の説明に重ならない");
            StringAssert.Contains("セーブできていません", Text("hint"));

            yield return GoFace(DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            yield return Press(Key.Space);
            yield return null;
            StringAssert.Contains("（セーブできていません）", Text("night-body"));
            AssertInside("night-body", "night-box");
            AssertInside("night-box", "night");
            yield return Press(Key.Enter);

            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            StringAssert.Contains(LongReason, Text("pause-problem"));
            foreach (var name in new[] { "pause-problem", "pause-hint", "pause-row-0", "pause-row-1", "pause-row-2" }) { AssertInside(name, "pause-menu"); }
            AssertInside("pause-menu", "pause");
            Assert.That(Text("pause-row-2-label"), Is.EqualTo("セーブせずにタイトルへ"));

            // 壊れたセーブの長い理由（確認の画面）
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Text("confirm-row-1-label"), Is.EqualTo("セーブせずにタイトルへ"));
            foreach (var name in new[] { "confirm-question", "confirm-row-0", "confirm-row-1" }) { AssertInside(name, "confirm-box"); }
            yield return Press(Key.Escape);

            // 読めるようになったので、確かめて置き換える。失敗の案内はどこにも残らない
            _store.ReadFailure = null;
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            Assert.That(Text("confirm-row-1-label"), Is.EqualTo("置き換えて、タイトルへ"));
            Assert.That(_store.Content, Is.EqualTo(save));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, Text("title-notice")), Is.EqualTo((FlowScreen.Title, "")));
            Assert.That(_store.Content, Is.Not.EqualTo(save));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Press(Key.Escape);
            Assert.That(Visible("pause-row-2") || Visible("pause-problem"), Is.False, "保存できていれば出ない");
        }

        [UnityTest]
        public IEnumerator 終わった試合のセーブを消せないと結果に理由を出しタイトルで消し直す()
        {
            yield return RunPilot(new Autopilot(), () => Flow.Screen == FlowScreen.Farm && Flow.State!.Day == 7);
            _store.WriteFailure = LongReason;
            yield return RunPilot(new Autopilot(), () => Flow.Screen == FlowScreen.Result);
            yield return null;
            Assert.That(Visible("result-notice"), Is.True);
            StringAssert.Contains(LongReason, Text("result-notice"));
            foreach (var name in new[] { "result-notice", "result-row-0", "result-row-1" }) { AssertInside(name, "result-box"); }
            AssertInside("result-box", "result");
            _store.WriteFailure = null;
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, Flow.CanContinue, _store.Content, Text("title-notice")), Is.EqualTo((FlowScreen.Title, false, (string?)null, "")));
        }

        /// <summary>差し替えがなくても、バッチ実行では本物の保存先を使わない。最初の読み込みから一時領域。</summary>
        [UnityTest]
        public IEnumerator 差し替えのない起動は一時領域のセーブだけを使う()
        {
            HidamariGame.SetOverridesForTests(3, _settings, null);
            if (!Application.isBatchMode)
            {
                Assert.Ignore("GUI のエディタでは本物の保存先になるので、読み込まない");
            }

            yield return LoadScene();
            var path = ((FileSaveStore)_game.FirstStore).FilePath;
            StringAssert.StartsWith(System.IO.Path.GetFullPath(Application.temporaryCachePath), path);
            Assert.That(path, Does.Not.StartWith(System.IO.Path.GetFullPath(Application.persistentDataPath)));
            _game.Store.TryDelete(out _);

            // 撮影の始めの確認が使う判定：一時フォルダの保存先だけを隔離とみなす
            Assert.That(HidamariGame.IsIsolated(_game.FirstStore), Is.True);
            Assert.That(HidamariGame.IsIsolated(HidamariGame.CreateStore(isolated: false)), Is.False);
            Assert.That(HidamariGame.IsIsolated(new MemorySaveStore()), Is.False);
        }

        [UnityTest]
        public IEnumerator タイトルの終了で終了の処理を呼ぶ()
        {
            for (var i = 0; i < FarmFlow.TitleQuit; i++) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(_quits, Is.EqualTo(1));
        }

        /// <summary>隔離した保存先は、シーンを読み直しても同じ場所。前の実行が残したフォルダは使わず、消しもしない。</summary>
        [UnityTest]
        public IEnumerator IsolatedFolderIsStableAcrossReloadsAndOwnedByThisRun()
        {
            if (!Application.isBatchMode) { Assert.Ignore("GUI のエディタでは本物の保存先になるので、読み込まない"); }
            HidamariGame.SetOverridesForTests(3, _settings, null);
            yield return LoadScene();
            var first = ((FileSaveStore)_game.FirstStore).FilePath;
            Assert.That(_game.Store.TryWrite("前のシーンの記録", out _), Is.True);
            yield return LoadScene();
            Assert.That(((FileSaveStore)_game.FirstStore).FilePath, Is.EqualTo(first));
            _game.Store.TryRead(out var text, out _);
            Assert.That(text, Is.EqualTo("前のシーンの記録"));
            Assert.That(_game.Store.TryDelete(out _), Is.True);
            StringAssert.IsMatch("^hidamari_isolated_[0-9a-f]{32}$", System.IO.Path.GetFileName(IsolatedSaveFolder.Current));
        }

        /// <summary>片付けの失敗（使用中・権限）は場所と理由を警告に残して続け、想定外の例外は隠さない。</summary>
        [Test]
        public void IsolatedFolderDeleteFailuresAreReportedAndUnexpectedOnesAreNotHidden()
        {
            var folder = System.IO.Path.Combine(Application.temporaryCachePath, "delete_test_" + System.Guid.NewGuid().ToString("N"));
            void Delete() => IsolatedSaveFolder.Delete(folder, path => System.IO.Directory.Delete(path, true));
            Assert.DoesNotThrow(Delete, "一度も保存していない");
            LogAssert.NoUnexpectedReceived();

            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, "save.txt");
            using (new System.IO.FileStream(file, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None))
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(System.IO.Path.GetFileName(folder) + ".*IOException"));
                Assert.DoesNotThrow(Delete);
            }

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(System.IO.Path.GetFileName(folder) + ".*UnauthorizedAccessException 権限"));
            Assert.DoesNotThrow(() => IsolatedSaveFolder.Delete(folder, _ => throw new System.UnauthorizedAccessException("権限")));
            Assert.Throws<System.InvalidOperationException>(() => IsolatedSaveFolder.Delete(folder, _ => throw new System.InvalidOperationException()));

            Delete();
            Assert.That(System.IO.Directory.Exists(folder), Is.False);
        }

        /// <summary>撮影中に隔離が破れていたら、保存先に一度も触れずに止める。</summary>
        [Test]
        public void CaptureStopsBeforeTouchingAStoreThatIsNotIsolated()
        {
            var normal = HidamariGame.CreateStore(isolated: false);
            Assert.Throws<System.InvalidOperationException>(() => HidamariGame.RequireIsolatedCapture(normal, capturing: true));
            Assert.DoesNotThrow(() => HidamariGame.RequireIsolatedCapture(normal, capturing: false));
            Assert.DoesNotThrow(() => HidamariGame.RequireIsolatedCapture(HidamariGame.CreateStore(isolated: true), capturing: true));
        }

        [UnityTest]
        public IEnumerator LateConfirmationInput([Values(true, false)] bool oldDirection,
            [Values(true, false)] bool oldDecision)
        {
            var original = MorningSave();
            _store.Content = original;
            yield return LoadScene();
            Time.timeScale = 1f;
            var direction = InputSystem.AddDevice<Keyboard>();
            var decision = InputSystem.AddDevice<Keyboard>();
            try
            {
                yield return new WaitForSecondsRealtime(0.2f);
                var old = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
                yield return null;
                yield return _keyboard.Tap(Key.Enter);
                yield return new WaitForSecondsRealtime(0.7f);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));

                // 各端末で最初のイベントにし、直前の通常入力より古いために機器側で落ちる列を避ける。
                void Send(Keyboard device, Key key, bool delayed)
                {
                    var at = delayed ? old : UnityEngine.InputSystem.LowLevel.InputState.currentTime;
                    InputSystem.QueueStateEvent(device, new UnityEngine.InputSystem.LowLevel.KeyboardState(key), at);
                    InputSystem.QueueStateEvent(device, new UnityEngine.InputSystem.LowLevel.KeyboardState(), at);
                }

                Send(direction, Key.DownArrow, oldDirection);
                yield return null;
                yield return null;
                var selected = Flow.MenuCursor;
                Send(decision, Key.Enter, oldDecision);
                yield return null;
                yield return null;
                var approved = !oldDirection && !oldDecision;
                Assert.That(_store.Writes, Is.EqualTo(approved ? 1 : 0));
                Assert.That(selected, Is.EqualTo(oldDirection ? 0 : 1));
                Assert.That(Flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.Confirm : approved ? FlowScreen.Farm : FlowScreen.Title));
                if (!approved) { Assert.That(_store.Content, Is.EqualTo(original)); }
            }
            finally
            {
                InputSystem.RemoveDevice(direction);
                InputSystem.RemoveDevice(decision);
            }
        }

        /// <summary>
        /// 確認の間にフォーカスを失うと「やめる」へ戻り、復帰後の Enter だけでは承認しない（3E10-05）。描き直した後に選び直せば承認できる。
        /// undrawn は描き直す前に実際に届いた操作、beforeDraw は描き直す前の時刻のまま後から届いた操作。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("start", "leave")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "unprocessed", "inside", "heldDecision", "undrawn", "beforeDraw", "fresh")] string path)
        {
            var store = new MemorySaveStore { Content = MorningSave(), ReadFailure = question == "leave" ? "使用中です" : null };
            HidamariGame.SetOverridesForTests(3, _settings, store);
            yield return LoadScene();
            yield return Pick(FarmFlow.TitleStart);
            if (question == "leave")
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
                store.ReadFailure = null;
                yield return Press(Key.Escape);
                yield return Pick(FarmFlow.PauseLeave);
            }

            var from = question == "leave" ? FlowScreen.Paused : FlowScreen.Title;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Time.timeScale = 1f;
            yield return new WaitForSecondsRealtime(0.6f);
            var (original, writes) = (store.Content, store.Writes);
            var asking = Flow.Screen;
            using var devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            static IEnumerator Settle()
            {
                for (var i = 0; i < 4; i++) { yield return null; }
            }

            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Settle();
            Assert.That(Flow.MenuCursor, Is.EqualTo(1));

            if (path is "escape" or "sameUpdate" or "unprocessed" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
            if (path == "heldDecision") { devices.Keys(a, InputState.currentTime, Key.Enter); }
            if (path != "unprocessed") { InputSystem.Update(); }
            _game.SendMessage("OnApplicationFocus", false);
            if (path is not ("sameUpdate" or "unprocessed" or "heldDecision"))
            {
                if (path == "inside")
                {
                    devices.Stroke(a, InputState.currentTime, Key.DownArrow);
                    devices.Stroke(a, InputState.currentTime, Key.Enter);
                }

                yield return null;
            }

            _game.SendMessage("OnApplicationFocus", true);
            var returned = InputState.currentTime;
            if (path == "undrawn")
            {
                devices.Stroke(b, returned, Key.DownArrow);
                devices.Stroke(b, returned, Key.Enter);
                InputSystem.Update();
            }

            yield return Settle();
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((asking, 0)));
            Assert.That((store.Writes, store.Content), Is.EqualTo((writes, original)));
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return Settle();
                    break;
                case "heldDecision":
                    devices.Keys(a, InputState.currentTime);
                    yield return Settle();
                    Assert.That((Flow.Screen, store.Writes), Is.EqualTo((asking, writes)), "失う前から押していた決定");
                    break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return Settle();
                    Assert.That(Flow.MenuCursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Settle();
            if (path == "fresh") { AssertApproved(); }
            else { Assert.That((Flow.Screen, store.Writes, store.Content), Is.EqualTo((from, writes, original))); }

            void AssertApproved()
            {
                if (question == "leave") { Assert.That((Flow.Screen, store.Writes, store.Content), Is.EqualTo((FlowScreen.Title, writes, original))); }
                else { Assert.That((store.Writes, store.Content != original), Is.EqualTo((writes + 1, true))); }
            }
        }

        /// <summary>メニューの行を選んで決定する。</summary>
        private IEnumerator Pick(int item)
        {
            for (var i = 0; i < 8 && Flow.MenuCursor != item; i++) { yield return Press(Key.DownArrow); }
            Assert.That(Flow.MenuCursor, Is.EqualTo(item));
            yield return Press(Key.Enter);
        }
    }
}
