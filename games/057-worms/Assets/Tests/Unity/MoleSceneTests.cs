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
using Terrain = Game.Core.Terrain;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードから送り、確かめたい処理をテスト側から呼ばない（013）。最初のシードは固定にする。
    /// </summary>
    public sealed class MoleSceneTests
    {
        private const string SceneName = "Mole";

        private TestKeyboard _keyboard = null!;
        private MoleSettings _settings = null!;
        private MoleGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<MoleSettings>();
            _settings.FinishTicks = 10;
            MoleGame.SetOverridesForTests(3, _settings);
            _quits = 0;
            MoleGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            MoleGame.SetOverridesForTests(null, null);
            MoleGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<MoleGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private BattleFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private string Text(string name) => Hud.Q<Label>(name).text;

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

        /// <summary>平らな地面（y = 0〜100）に人間 1 匹（x = 300）と CPU 1 匹（x = 700）。人間から始める。</summary>
        private Battle FlatBattle(int seed)
        {
            var rules = BattleRules.From(_settings.ToConfig());
            var sketch = new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 100);
            var worms = new List<(int, int, int)> { (0, 300, World.PlaceAbove(rules, sketch, 300)), (1, 700, World.PlaceAbove(rules, sketch, 700)) };
            return Battle.FromWorld(World.FromSketch(rules, sketch, worms), seed, 0);
        }

        private IEnumerator StartMatch()
        {
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.IsHumanTurn, Is.True);
        }

        /// <summary>地形のテクスチャの全ピクセルが、マスクから決めた色（空は透明）と一致する。</summary>
        private void AssertTextureMatches(World world, string context)
        {
            var tex = _game.Stage.TerrainTexture!;
            Assert.That(tex.width, Is.EqualTo(Terrain.Width));
            Assert.That(tex.height, Is.EqualTo(Terrain.Height));
            var pixels = tex.GetPixels32();
            var wrong = 0;
            var first = "";
            for (var y = 0; y < Terrain.Height; y++)
            {
                for (var x = 0; x < Terrain.Width; x++)
                {
                    var actual = pixels[(y * Terrain.Width) + x];
                    var expected = MoleStage.PixelColor(world.Terrain, x, y);
                    var solid = world.Terrain.IsSolid(x, y);
                    if ((actual.a > 0) != solid || !actual.Equals(expected))
                    {
                        if (wrong == 0) { first = $"({x},{y}) 固体={solid} 描画={actual} 期待={expected}"; }
                        wrong++;
                    }
                }
            }

            Assert.That(wrong, Is.Zero, $"{context}：食い違い {wrong} ピクセル、最初 {first}");
        }

        [UnityTest]
        public IEnumerator Stageは生成と同じ構成でタイトルは飾りの地形だけを描く()
        {
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(Visible("bottom"), Is.False);
            Assert.That(Flow.Battle, Is.Null);
            AssertTextureMatches(_game.ShownWorld, "タイトル");
            foreach (var r in _game.Stage.WormRenderers) { Assert.That(r.enabled, Is.False); }
            Assert.That(_game.Stage.Crosshair.enabled, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 爆発の後の地形のテクスチャは変わった範囲だけ書き換えてマスクと一致する()
        {
            Flow.BattleFactory = FlatBattle;
            yield return StartMatch();
            var world = Flow.Battle!.World;
            AssertTextureMatches(world, "開始");
            var repaints = _game.Stage.Repaints;

            // 盤の角・上の縁・重なる爆発・草の下の土が草に変わる浅い穴・地形の無い空
            var spots = new (int X, int Y, Weapon W)[]
            {
                (0, 0, Weapon.Dynamite), (Terrain.Width - 1, 100, Weapon.Bazooka), (480, 100, Weapon.Bazooka),
                (500, 90, Weapon.Grenade), (150, 103, Weapon.Shotgun), (480, 400, Weapon.Bazooka), (820, 60, Weapon.Dynamite),
            };
            foreach (var (x, y, w) in spots)
            {
                world.Explode(x, y, w);
                _game.Render();
                AssertTextureMatches(world, $"爆発 ({x},{y}) {w}");
            }

            Assert.That(_game.Stage.Repaints, Is.EqualTo(repaints + spots.Length), "爆発ごとに 1 回書き換える");
            var last = _game.Stage.LastRepaint;
            Assert.That(last.MaxX - last.MinX + 1, Is.LessThan(Terrain.Width), "全体ではなく範囲だけ");
            _game.Render();
            Assert.That(_game.Stage.Repaints, Is.EqualTo(repaints + spots.Length), "変わらなければ書き換えない");

            // 円が盤の上の外だけ（上方で破裂した手榴弾）：変わった範囲が空になるので書き換えず、例外も出さない
            world.Explode(480, Terrain.Height + 80, Weapon.Grenade);
            _game.Render();
            Assert.That(_game.Stage.Repaints, Is.EqualTo(repaints + spots.Length), "盤の外だけなら書き換えない");
            AssertTextureMatches(world, "盤の外の爆発");
            world.Explode(300, 100, Weapon.Bazooka);
            _game.Render();
            Assert.That(_game.Stage.Repaints, Is.EqualTo(repaints + spots.Length + 1), "次の爆発は描く");
            AssertTextureMatches(world, "盤の外の爆発の後");
            Flow.BattleFactory = null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator キーで歩き狙いSpaceを溜めて撃つと穴が描かれる()
        {
            Flow.BattleFactory = FlatBattle;
            yield return StartMatch();
            var battle = Flow.Battle!;
            var me = battle.World.Worms[battle.ActiveWorm];
            Assert.That(me.Team, Is.EqualTo(BattleFlow.HumanTeam));
            Assert.That(_game.Stage.Crosshair.enabled, Is.True, "構えの間は照準");

            var x = me.X;
            _keyboard.Hold(Key.D);
            yield return Ticks(30);
            Assert.That(me.X, Is.GreaterThan(x), "押している間は歩く");
            _keyboard.Hold();
            yield return Ticks(1);
            x = me.X;
            yield return Ticks(10);
            Assert.That(me.X, Is.EqualTo(x), "離したら止まる");
            Assert.That(_game.Stage.WormRenderers[me.Id].transform.localPosition.x, Is.EqualTo(FieldLayout.World(me.X, me.Y).x).Within(1e-4f), "描画は Core の位置");

            var aim = battle.Aim;
            _keyboard.Hold(Key.UpArrow);
            yield return Ticks(20);
            _keyboard.Hold();
            yield return Ticks(1);
            Assert.That(battle.Aim, Is.GreaterThan(aim), "↑で狙いが上がる");
            StringAssert.Contains($"{battle.Aim}°", Text("aim"));

            yield return Press(Key.Digit1);
            Assert.That(battle.Weapon, Is.EqualTo(Weapon.Bazooka));
            _keyboard.Hold(Key.Space);
            yield return Ticks(30);
            Assert.That(Flow.IsCharging, Is.True);
            Assert.That(_game.Stage.PowerBar.enabled, Is.True, "溜めている間はゲージ");
            Assert.That(battle.World.Projectiles.Count, Is.Zero, "押している間は撃たない");
            _keyboard.Hold();
            yield return Ticks(2);
            Assert.That(battle.ShotsFired, Is.EqualTo(1), "離すと撃つ");
            Assert.That(battle.World.Projectiles.Count, Is.EqualTo(1));
            Assert.That(_game.Stage.ProjectileRenderers[0].enabled, Is.True);

            var revision = battle.World.Terrain.Revision;
            for (var i = 0; i < 600 && battle.World.Terrain.Revision == revision; i++) { yield return Ticks(1); }
            Assert.That(battle.World.Terrain.Revision, Is.GreaterThan(revision), "破裂して地形が削れる");
            Assert.That(_game.Stage.BlastRenderers[0].enabled, Is.True, "閃光");
            AssertTextureMatches(battle.World, "撃った後");
            yield return Ticks(BattleFlow.BlastTicks + 1);
            var blast = _game.Stage.BlastRenderers[0];
            Assert.That(!blast.enabled || blast.color.a <= 1e-4f, Is.True, "閃光は Tick で歳を取って消える");
            Flow.BattleFactory = null;
        }

        [UnityTest]
        public IEnumerator ショットガンは数字キーで選び直しても3発目を撃てない()
        {
            Flow.BattleFactory = FlatBattle;
            yield return StartMatch();
            var battle = Flow.Battle!;
            for (var i = 0; i < 3; i++)
            {
                yield return Press(Key.Digit3);
                yield return Press(Key.Space);
            }

            Assert.That(battle.Weapon, Is.EqualTo(Weapon.Shotgun));
            Assert.That(battle.ShotsFired, Is.EqualTo(battle.Rules.ShotgunShots), "設定の発数まで");
            Assert.That(battle.Phase, Is.Not.EqualTo(TurnPhase.Aiming), "撃ち切って構えを終えた");
            Flow.BattleFactory = null;
        }

        [UnityTest]
        public IEnumerator CPUのターンの人間の操作は拒否され人物は動かない()
        {
            Flow.BattleFactory = FlatBattle;
            yield return StartMatch();
            var battle = Flow.Battle!;
            yield return Press(Key.Backspace);
            for (var i = 0; i < 400 && battle.ActiveTeam != BattleFlow.CpuTeam; i++) { yield return Ticks(1); }
            Assert.That(battle.ActiveTeam, Is.EqualTo(BattleFlow.CpuTeam), "パスで CPU の番へ");
            Assert.That(Flow.IsHumanTurn, Is.False);
            StringAssert.Contains("CPU", Text("turn"));

            var human = battle.World.Worms[0];
            var x = human.X;
            var aim = battle.Aim;
            var rejects = Flow.Cues.Reject;
            _keyboard.Hold(Key.A);
            yield return Ticks(5);
            _keyboard.Hold();
            yield return Press(Key.Space);
            yield return Press(Key.W);
            yield return Press(Key.Enter);
            Assert.That(Flow.Cues.Reject, Is.GreaterThan(rejects), "拒否の音");
            Assert.That(human.X, Is.EqualTo(x), "人間の人物は動かない");
            Assert.That(battle.ShotsFired, Is.Zero, "CPU の番に撃てない");
            Assert.That(battle.World.Projectiles.Count, Is.Zero);
            Assert.That(battle.ActiveTeam, Is.EqualTo(BattleFlow.CpuTeam));
            Flow.BattleFactory = null;
        }

        [UnityTest]
        public IEnumerator 一時停止とフォーカス喪失で時計が止まり押していたキーを忘れる()
        {
            Flow.BattleFactory = FlatBattle;
            yield return StartMatch();
            var battle = Flow.Battle!;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var tick = battle.Tick;
            yield return Ticks(10);
            Assert.That(battle.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));

            _keyboard.Hold(Key.D);
            yield return Ticks(2);
            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return Ticks(5);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            _keyboard.Hold();
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var x = battle.World.Worms[battle.ActiveWorm].X;
            yield return Ticks(10);
            Assert.That(battle.World.Worms[battle.ActiveWorm].X, Is.EqualTo(x), "喪失の前に押していたキーは押し直すまで効かない");
            Flow.BattleFactory = null;
        }

        [UnityTest]
        public IEnumerator 試合からタイトルへ戻ると起動直後と同じ表示()
        {
            var startup = _game.Stage.TerrainTexture!.GetPixels32();
            yield return StartMatch();
            yield return Press(Key.Digit4); // ダイナマイトを足元に置いて地形を削る
            yield return Press(Key.Space);
            var battle = Flow.Battle!;
            var revision = battle.World.Terrain.Revision;
            for (var i = 0; i < 600 && battle.World.Terrain.Revision == revision; i++) { yield return Ticks(1); }
            Assert.That(battle.World.Terrain.Revision, Is.GreaterThan(revision), "試合の地形が削れた");
            Assert.That(Visible("top"), Is.True);

            yield return Press(Key.Escape);
            yield return Press(Key.S);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(Visible("bottom"), Is.False);
            Assert.That(_game.Stage.TerrainTexture!.GetPixels32(), Is.EqualTo(startup), "地形の絵が起動直後と同じ");
            foreach (var r in _game.Stage.WormRenderers) { Assert.That(r.enabled, Is.False); }
            foreach (var r in _game.Stage.ProjectileRenderers) { Assert.That(r.enabled, Is.False); }
            foreach (var r in _game.Stage.BlastRenderers) { Assert.That(r.enabled, Is.False); }
            Assert.That(_game.Stage.Crosshair.enabled, Is.False);
            Assert.That(_game.Stage.PowerBar.enabled, Is.False);
            for (var i = 0; i < FieldLayout.WormSlots; i++)
            {
                var hp = Hud.Q<Label>("hp-" + i);
                if (hp != null) { Assert.That(hp.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), $"体力の札 {i}"); }
            }
        }

        [UnityTest]
        public IEnumerator 操縦役のキー入力だけで1試合を決着させ再戦できる()
        {
            _settings.MaxTurns = 16;
            MoleGame.SetOverridesForTests(5, _settings);
            yield return LoadScene();
            yield return Press(Key.Enter);
            var pilot = new Pilot(_settings.ToCpu());
            var held = new HashSet<Key>();
            var humanShots = 0;
            for (var t = 0; t < 40000 && Flow.Screen == FlowScreen.Playing; t++)
            {
                var before = new HashSet<Key>(held);
                var taps = new List<Key>();
                pilot.Drive(Flow, intent =>
                {
                    var key = KeyOf(intent);
                    if (intent.Button == InputButton.Skip) { taps.Add(key); }
                    else if (intent.Pressed) { held.Add(key); }
                    else
                    {
                        if (!before.Contains(key)) { taps.Add(key); }
                        held.Remove(key);
                    }
                });

                var keys = new List<Key>(held);
                keys.AddRange(taps);
                _keyboard.Hold(keys.ToArray());
                yield return null;
                if (taps.Count > 0)
                {
                    _keyboard.Hold(new List<Key>(held).ToArray());
                    yield return null;
                }

                var fired = Flow.Cues.Fire;
                var human = Flow.IsHumanTurn;
                Flow.StepTicks(1);
                if (human && Flow.Cues.Fire > fired) { humanShots++; }
            }

            _keyboard.Hold();
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "決着して結果へ");
            Assert.That(humanShots, Is.GreaterThan(0), "人間のチームがキーで撃った");
            Assert.That(Flow.Outcome, Is.Not.Null);
            Assert.That(Visible("result"), Is.True);
            Assert.That(Text("outcome"), Is.Not.Empty);
            AssertTextureMatches(Flow.Battle!.World, "試合の終わり");
            var seed = Flow.MatchSeed;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.MatchSeed, Is.Not.EqualTo(seed), "再戦は新しいシード");
            AssertTextureMatches(Flow.Battle!.World, "再戦の始め");
        }

        private static Key KeyOf(Intent intent) => intent.Button switch
        {
            InputButton.Left => Key.A,
            InputButton.Right => Key.D,
            InputButton.Up => Key.W,
            InputButton.Down => Key.S,
            InputButton.Fire => Key.Space,
            InputButton.Skip => Key.Backspace,
            InputButton.Weapon => Key.Digit1 + intent.Key,
            _ => throw new System.ArgumentOutOfRangeException(nameof(intent), intent.Button.ToString()),
        };

        [UnityTest]
        public IEnumerator タイトルから遊び方と終了を選べる()
        {
            yield return Press(Key.S);
            yield return Press(Key.Enter);
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Press(Key.W);
            Assert.That(_quits, Is.Zero);
            yield return Press(Key.Enter);
            Assert.That(_quits, Is.EqualTo(1));
        }

        /// <summary>
        /// 計測（README に記録）：CPU どうしの通しで <see cref="Battle.Step"/> の時間、CPU の考える 1 Tick の時間、地形の書き換えの時間を Mono で測る。
        /// 時間の上限は確かめない（機械に依る）。各サンプルが実際に処理を通したこと（爆発・評価・書き換え）だけを確かめる。
        /// </summary>
        [UnityTest]
        public IEnumerator 計測_ステップとCPUと地形の書き換え()
        {
            var config = _settings.ToConfig();
            var cpu = _settings.ToCpu();
            var battle = Battle.Create(config, 2026);
            var gunners = new[] { new CpuGunner(0, cpu, 2026), new CpuGunner(1, cpu, 2026) };
            var steps = new List<double>();
            var thinks = new List<double>();
            var stepsWithBlast = new List<double>();
            var watch = new Stopwatch();
            for (var t = 0; t < 6000 && !battle.IsOver; t++)
            {
                var g = gunners[battle.ActiveTeam];
                var evaluated = g.Planner?.Evaluated ?? 0;
                watch.Restart();
                g.Act(battle);
                watch.Stop();
                if ((g.Planner?.Evaluated ?? 0) > evaluated) { thinks.Add(watch.Elapsed.TotalMilliseconds); }
                var revision = battle.World.Terrain.Revision;
                watch.Restart();
                battle.Step();
                watch.Stop();
                steps.Add(watch.Elapsed.TotalMilliseconds);
                if (battle.World.Terrain.Revision != revision) { stepsWithBlast.Add(watch.Elapsed.TotalMilliseconds); }
            }

            // 地形の書き換え：試合を始め、半径 40 の爆発ごとの書き換えと、全体の書き換え（別の世界を描く）を測る
            yield return StartMatch();
            var world = Flow.Battle!.World;
            var partial = new List<double>();
            var rng = new System.Random(57);
            for (var i = 0; i < 40; i++)
            {
                var repaints = _game.Stage.Repaints;
                world.Explode(rng.Next(0, Terrain.Width), rng.Next(30, 300), Weapon.Bazooka);
                watch.Restart();
                _game.Stage.Show(world, Flow);
                watch.Stop();
                if (_game.Stage.Repaints > repaints) { partial.Add(watch.Elapsed.TotalMilliseconds); }
            }

            var full = new List<double>();
            var other = World.Generate(BattleRules.From(config), 99);
            for (var i = 0; i < 10; i++)
            {
                watch.Restart();
                _game.Stage.Show(i % 2 == 0 ? other : world, Flow);
                watch.Stop();
                full.Add(watch.Elapsed.TotalMilliseconds);
            }

            _game.Render();
            Assert.That(steps.Count, Is.GreaterThan(1000));
            Assert.That(stepsWithBlast.Count, Is.GreaterThan(0), "爆発を含む Step を測った");
            Assert.That(thinks.Count, Is.GreaterThan(0), "CPU の評価を測った");
            Assert.That(partial.Count, Is.GreaterThan(0), "部分の書き換えを測った");
            Debug.Log($"[計測] Battle.Step {steps.Count} 回 p50={P(steps, 50):F3} p95={P(steps, 95):F3} 最大={P(steps, 100):F3} ms／爆発を含む Step {stepsWithBlast.Count} 回 p95={P(stepsWithBlast, 95):F3} ms／" +
                $"CPU の評価 1 Tick（{cpu.EvalPerTick} 個）{thinks.Count} 回 p50={P(thinks, 50):F3} p95={P(thinks, 95):F3} 最大={P(thinks, 100):F3} ms／" +
                $"地形の部分の書き換え {partial.Count} 回 p50={P(partial, 50):F3} p95={P(partial, 95):F3} ms／全体の書き換え p50={P(full, 50):F3} ms");
            yield return null;
        }

        private static double P(List<double> values, int percent)
        {
            var sorted = new List<double>(values);
            sorted.Sort();
            var index = System.Math.Min(sorted.Count - 1, (int)System.Math.Ceiling(percent / 100.0 * sorted.Count) - 1);
            return sorted[System.Math.Max(0, index)];
        }
    }
}
