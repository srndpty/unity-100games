#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class MobaSceneTests
    {
        private const string SceneName = "Moba";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private MobaSettings _settings = null!;
        private MobaGame _game = null!;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<MobaSettings>();
            _settings.FinishTicks = 5;
            _settings.Rules.StartGold = 1000;
            MobaGame.SetOverridesForTests(3, _settings);
            MobaGame.QuitHandler = () => { };
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<MobaGame>();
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
            MobaGame.SetOverridesForTests(null, null);
            MobaGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private MobaFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Ticks(int ticks)
        {
            Flow.StepTicks(ticks);
            yield return Frames(2);
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>パネルの点を画面の点にする（MobaGame.PanelPoint の逆。拡縮と平行移動を 2 点から求める）。</summary>
        private Vector2 ScreenOfPanel(Vector2 panel)
        {
            var p = Hud.panel;
            var o = RuntimePanelUtils.ScreenToPanel(p, Vector2.zero);
            var a = RuntimePanelUtils.ScreenToPanel(p, new Vector2(100f, 100f));
            var down = new Vector2((panel.x - o.x) * 100f / (a.x - o.x), (panel.y - o.y) * 100f / (a.y - o.y));
            return new Vector2(down.x, Screen.height - down.y);
        }

        private IEnumerator ClickButton(string name)
        {
            yield return Frames(1);
            var center = _game.Hud!.ButtonCenter(name);
            Assert.That(center, Is.Not.Null, $"ボタン {name} が見えている");
            yield return _mouse.Click(ScreenOfPanel(center!.Value));
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>レーンの点をマウスでクリックして 1 Tick 進める（画面の中で HUD に隠れていないことを確かめる）。</summary>
        private IEnumerator ClickLane(Vec2i p, bool right = true)
        {
            yield return Frames(1);
            var screen = _game.ScreenOf(p);
            Assert.That(screen.x >= 0 && screen.x < Screen.width && screen.y >= 0 && screen.y < Screen.height, Is.True, $"{p} が画面の中");
            Assert.That(_game.Hud!.Blocks(_game.PanelPoint(screen)!.Value), Is.False, $"{p} が HUD に隠れていない");
            yield return _mouse.Click(screen, right);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        private IEnumerator StartMatch(HeroKind hero)
        {
            yield return ClickButton("title-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HeroSelect));
            yield return ClickButton("select-" + (int)hero);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.HumanHero, Is.EqualTo(hero));
        }

        private static Vec2i C(double x, double y) => new((int)(x * Lane.Cell), (int)(y * Lane.Cell));

        /// <summary>英雄 2 人とミニオンを指定の位置に置いた試合（波なし）。</summary>
        private static System.Func<int, HeroKind, Match> Scene(Vec2i blue, Vec2i red, params (Team Team, MinionKind Kind, Vec2i Position)[] minions) => (seed, hero) =>
        {
            var setup = new MatchSetup { BlueHero = hero, RedHero = MobaFlow.Opponent(hero), Waves = false };
            setup.HeroAt[0] = blue;
            setup.HeroAt[1] = red;
            setup.Minions.AddRange(minions);
            return new Match(GameRules.Default, seed, setup);
        };

        // ---- 画面と操作 ----

        [UnityTest]
        public IEnumerator TitleSelectAndStartWithKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HeroSelect));
            Assert.That(Visible("select"), Is.True);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.HumanHero, Is.EqualTo(HeroKind.Mage));
            Assert.That(Flow.Match!.Hero(Team.Red)!.HeroKind, Is.EqualTo(HeroKind.Blade));
            Assert.That(Visible("bottom"), Is.True);
            Assert.That(_game.Stage.HeroRing.enabled, Is.True);
            Assert.That(_game.Hud!.TextOf("hero-name"), Does.Contain("術士"));
        }

        [UnityTest]
        public IEnumerator RightClickMovesOnGroundAndAttacksTheEnemyUnderTheMouse()
        {
            Flow.MatchFactory = Scene(C(20, 6), C(60, 6), (Team.Red, MinionKind.Melee, C(26, 4)));
            yield return StartMatch(HeroKind.Blade);
            Flow.CpuEnabled = false;
            var hero = Flow.Match!.Hero(Team.Blue)!;
            var x = hero.Position.X;
            yield return ClickLane(C(17, 9));
            Assert.That(Flow.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Move));
            yield return Ticks(10);
            Assert.That(hero.Position.X, Is.LessThan(x), "右クリックした地面へ歩く");

            var minion = Flow.Match.Actors.First(a => a.IsMinion);
            yield return ClickLane(minion.Position);
            Assert.That(Flow.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Attack));
            Assert.That(hero.OrderTarget, Is.EqualTo(minion.Id));
            yield return Ticks(80);
            Assert.That(minion.Hp, Is.LessThan(minion.MaxHp), "追って殴る");
        }

        [UnityTest]
        public IEnumerator SkillKeyCastsTowardTheMouseAndShowsTheCooldown()
        {
            Flow.MatchFactory = Scene(C(20, 6), C(60, 6), (Team.Red, MinionKind.Melee, C(25, 6)));
            yield return StartMatch(HeroKind.Mage);
            Flow.CpuEnabled = false;
            var minion = Flow.Match!.Actors.First(a => a.IsMinion);
            _mouse.Move(_game.ScreenOf(minion.Position));
            yield return Frames(2);
            yield return Press(Key.Q);
            Assert.That(Flow.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Cast));
            Assert.That(Flow.LastRejection, Is.EqualTo(Rejection.None));
            Assert.That(Flow.Cues.Skill, Is.EqualTo(1));
            yield return Ticks(10);
            Assert.That(minion.Hp, Is.LessThan(minion.MaxHp), "マウスの方向へ飛んだ光弾が当たる");
            Assert.That(_game.Hud!.TextOf("skill-0"), Does.Contain("あと"));
            yield return Press(Key.Q);
            Assert.That(Flow.LastRejection, Is.EqualTo(Rejection.OnCooldown));
        }

        [UnityTest]
        public IEnumerator ShopOpensInTheFountainAndBuysWithTheMouseAndKeys()
        {
            yield return StartMatch(HeroKind.Blade);
            Flow.CpuEnabled = false;
            var hero = Flow.Match!.Hero(Team.Blue)!;
            yield return Press(Key.B);
            Assert.That(Flow.ShopOpen, Is.True);
            Assert.That(Visible("shop"), Is.True);
            yield return ClickButton("shop-0");
            Assert.That(hero.Tier(UpgradeKind.Attack), Is.EqualTo(1));
            Assert.That(hero.Gold, Is.EqualTo(700));
            yield return Press(Key.Digit2);
            Assert.That(hero.Tier(UpgradeKind.Health), Is.EqualTo(1));
            Assert.That(_game.Hud!.TextOf("shop-1"), Does.Contain("段 1/3"));
            yield return Press(Key.Escape);
            Assert.That(Flow.ShopOpen, Is.False);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "Esc は強化の画面を閉じるだけ");

            // 泉の外では開けない。
            yield return ClickLane(C(12, 6));
            yield return Ticks(60);
            yield return Press(Key.B);
            Assert.That(Flow.ShopOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator PauseStopsTheClockAndTheRefocusClickIsDropped()
        {
            yield return StartMatch(HeroKind.Blade);
            yield return Ticks(10);
            var tick = Flow.Match!.Tick;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return Ticks(20);
            Assert.That(Flow.Match!.Tick, Is.EqualTo(tick));
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            yield return ClickButton("pause-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "ウィンドウを選び直すクリックは捨てる");
            yield return ClickButton("pause-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return Ticks(5);
            Assert.That(Flow.Match!.Tick, Is.EqualTo(tick + 6), "再開のクリックの Tick と 5 Tick");
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            yield return StartMatch(HeroKind.Mage);
            yield return ClickLane(C(14, 7));
            yield return Ticks(600);
            Assert.That(Snapshot(), Is.Not.EqualTo(startup));
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return ClickButton("pause-1");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            Assert.That(Snapshot(), Is.EqualTo(startup), "タイトルの表示は起動直後と同じ");
            Assert.That(_game.Stage.HeroRing.enabled || _game.Stage.RangeRing.enabled, Is.False);
            Assert.That(_game.Stage.ProjectileRenderers.Count(r => r.enabled) + _game.Stage.Beams.Count(r => r.enabled), Is.Zero);
        }

        private string Snapshot()
        {
            var s = new System.Text.StringBuilder();
            foreach (var r in _game.Stage.ActorRenderers.Where(r => r.enabled)) { s.Append(r.transform.localPosition).Append(r.sprite.name).Append(';'); }
            foreach (var r in _game.Stage.StructureRenderers) { s.Append(r.color).Append(';'); }
            s.Append(_game.ViewCamera.transform.position);
            return s.ToString();
        }

        // ---- 通し ----

        /// <summary>操縦役（術士、シード 3。App の統計で勝つ組）が、実シーンの入力の経路だけで CPU の基地を壊し、結果から再戦する。</summary>
        [UnityTest]
        public IEnumerator ThePilotWinsThroughTheSceneAndRematchStartsFresh()
        {
            _settings.Rules.StartGold = 0;
            Flow.MatchFactory = null;
            _game.Reinitialize(3);
            var pilot = new Pilot(CpuSettings.Sharp());
            yield return StartMatch(HeroKind.Mage);
            var serial = Flow.MatchSerial;
            for (var frame = 0; frame < 2000 && Flow.Screen == FlowScreen.Playing; frame++)
            {
                for (var i = 0; i < 20 && Flow.Screen == FlowScreen.Playing; i++)
                {
                    pilot.Act(Flow);
                    Flow.StepTicks(1);
                }

                _game.Render();
                yield return null;
                Assert.That(_game.Stage.Overflow, Is.Zero);
            }

            for (var i = 0; i < 20 && Flow.Screen == FlowScreen.Playing; i++) { yield return Ticks(1); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Flow.Outcome, Is.EqualTo(Outcome.Win));
            Assert.That(Flow.Match!.EndReason, Is.EqualTo(EndReason.BaseDestroyed));
            Assert.That(pilot.Mismatched, Is.Zero);
            yield return Frames(2);
            Assert.That(Visible("result"), Is.True);
            Assert.That(_game.Hud!.TextOf("outcome"), Is.EqualTo("勝利！"));
            yield return ClickButton("result-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.MatchSerial, Is.EqualTo(serial + 1));
            Assert.That(Flow.Match!.Tick, Is.LessThanOrEqualTo(1));
        }

        // ---- 計測 ----

        /// <summary>両陣営 30 体ずつのミニオンと英雄 2 人が画面の中でぶつかる試合。</summary>
        private static System.Func<int, HeroKind, Match> Crowd() => (seed, hero) =>
        {
            var setup = new MatchSetup { BlueHero = hero, RedHero = MobaFlow.Opponent(hero), Waves = false };
            setup.HeroAt[0] = C(30, 6);
            setup.HeroAt[1] = C(42, 6);
            for (var i = 0; i < 30; i++)
            {
                var kind = i % 3 == 0 ? MinionKind.Ranged : MinionKind.Melee;
                var p = C(32 - (i / 10 * 1.2), 1.5 + (i % 10 * 0.9));
                setup.Minions.Add((Team.Blue, kind, p));
                setup.Minions.Add((Team.Red, kind, Lane.Mirror(p)));
            }

            return new Match(GameRules.Default, seed, setup);
        };

        [UnityTest]
        public IEnumerator FrameTimeWithSixtyMinionsIsMeasured()
        {
            Flow.MatchFactory = Crowd();
            yield return StartMatch(HeroKind.Mage);
            var m = Flow.Match!;
            var step = new List<double>();
            var draw = new List<double>();
            var sw = new Stopwatch();
            for (var frame = 0; frame < 300 && m.Status == MatchStatus.Running; frame++)
            {
                sw.Restart();
                Flow.StepTicks(1);
                sw.Stop();
                step.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                _game.Render();
                sw.Stop();
                draw.Add(sw.Elapsed.TotalMilliseconds);
                Assert.That(_game.Stage.Overflow, Is.Zero, "置き場が足りる");
                yield return null;
            }

            Assert.That(step.Count, Is.EqualTo(300));
            step.Sort();
            draw.Sort();
            string P(List<double> x, int q) => x[(x.Count - 1) * q / 100].ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            Debug.Log($"[Perf] ミニオン 60・英雄 2：Tick（Core と Flow と CPU）p50 {P(step, 50)} ms・p95 {P(step, 95)} ms、描画（Stage と HUD）p50 {P(draw, 50)} ms・p95 {P(draw, 95)} ms（{step.Count} フレーム、{Screen.width}×{Screen.height}）");
            Assert.That(double.Parse(P(step, 95), System.Globalization.CultureInfo.InvariantCulture) + double.Parse(P(draw, 95), System.Globalization.CultureInfo.InvariantCulture), Is.LessThan(16.7), "1 フレーム（60fps）に収まる");
        }

        [UnityTest]
        public IEnumerator DrawingTheStageAllocatesNothing()
        {
            Flow.MatchFactory = Crowd();
            yield return StartMatch(HeroKind.Mage);
            Flow.StepTicks(30);
            _game.enabled = false;
            var title = new Match(GameRules.Default, 1);
            using var recorder = global::Unity.Profiling.ProfilerRecorder.StartNew(global::Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame");
            for (var i = 0; i < 5; i++) { yield return null; }
            var idle = new List<long>();
            for (var i = 0; i < 30; i++)
            {
                yield return null;
                idle.Add(recorder.LastValue);
            }

            var drawn = new List<long>();
            for (var i = 0; i < 30; i++)
            {
                for (var k = 0; k < 10; k++) { _game.Stage.Show(Flow, title); }
                yield return null;
                drawn.Add(recorder.LastValue);
            }

            // 計測の仕組みが割り当てを見つけられることを先に確かめる（027）。
            var probe = new List<long>();
            for (var i = 0; i < 5; i++)
            {
                _ = new byte[4096];
                yield return null;
                probe.Add(recorder.LastValue);
            }

            _game.enabled = true;

            // 何もしないフレームでも数百バイトを数えることがある（038）。0 でないフレームの数と大きさで、何もしないフレームと比べる。
            var idleMax = idle.Max();
            var over = drawn.Count(v => v > idleMax);
            var nonZeroIdle = idle.Count(v => v > 0);
            var nonZeroDrawn = drawn.Count(v => v > 0);
            Debug.Log($"[Perf] Stage.Show ×10 のフレームの GC 割り当て：0 でないフレーム {nonZeroDrawn}/30・最大 {drawn.Max()} B・何もしないフレームの最大を超えたフレーム {over}（何もしないフレーム：0 でない {nonZeroIdle}/30・最大 {idleMax} B。4096 B を割り当てたフレームの最小 {probe.Min()} B）。描画 [{string.Join(",", drawn)}] 何もしない [{string.Join(",", idle)}]");
            Assert.That(probe.Min(), Is.GreaterThanOrEqualTo(4096), "計測が割り当てを見つける");
            Assert.That(over, Is.LessThanOrEqualTo(2), "描画 10 回のフレームが、何もしないフレームより割り当てることはほとんどない");
            Assert.That(nonZeroDrawn, Is.LessThanOrEqualTo(nonZeroIdle + 3), "描画は毎フレーム割り当てない");
        }
    }
}
