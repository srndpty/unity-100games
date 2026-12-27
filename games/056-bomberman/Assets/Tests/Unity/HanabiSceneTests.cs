#nullable enable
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

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードから送り、確かめたい処理をテスト側から呼ばない（013）。最初のシードは固定にする。
    /// </summary>
    public sealed class HanabiSceneTests
    {
        private const string SceneName = "Hanabi";

        private TestKeyboard _keyboard = null!;
        private HanabiSettings _settings = null!;
        private HanabiGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HanabiSettings>();
            _settings.ReadyTicks = 10;
            _settings.FinishTicks = 10;
            _settings.TimeLimitSeconds = 90;
            HanabiGame.SetOverridesForTests(3, _settings);
            _quits = 0;
            HanabiGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HanabiGame.SetOverridesForTests(null, null);
            HanabiGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HanabiGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private BombFlow Flow => _game.Flow;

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

        private IEnumerator StartMatch()
        {
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            // 押した Tick でよーいが 1 つ進むので、残りを進めると試合の Tick 0 で動き出す
            yield return Ticks(_settings.ReadyTicks - 1);
            Assert.That(Flow.IsRunning, Is.True);
            Assert.That(Flow.Match!.Tick, Is.Zero);
        }

        [UnityTest]
        public IEnumerator Stageは生成と同じ配置でタイトルは柱と4人を描く()
        {
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            for (var cell = 0; cell < StageLayout.CellCount; cell++)
            {
                var pillar = Arena.IsStandardPillar(StageLayout.Width, StageLayout.Height, cell % StageLayout.Width, cell / StageLayout.Width);
                Assert.That(_game.Stage.Blocks[cell].enabled, Is.EqualTo(pillar), $"マス {cell}");
            }

            for (var s = 0; s < Match.Seats; s++)
            {
                var r = _game.Stage.FighterRenderers[s];
                Assert.That(r.enabled, Is.True);
                Assert.That(r.transform.localPosition, Is.EqualTo(StageLayout.World(Arena.SpawnColumn(15, s), Arena.SpawnRow(13, s))));
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator キーを押している間だけ歩き花火玉は押した瞬間に1回置く()
        {
            yield return StartMatch();
            var me = Flow.Match!.Fighters[0];
            var startX = me.Body.X;
            _keyboard.Hold(Key.D);
            yield return Ticks(6);
            Assert.That(me.Body.X, Is.GreaterThan(startX), "押している間は歩く");
            _keyboard.Hold();
            yield return Ticks(1);
            var x = me.Body.X;
            yield return Ticks(5);
            Assert.That(me.Body.X, Is.EqualTo(x), "離したら止まる");
            Assert.That(_game.Stage.FighterRenderers[0].transform.localPosition.x, Is.EqualTo(StageLayout.WorldOfBody(me.Body.X, me.Body.Y).x).Within(1e-4f), "描画は Core の位置");

            yield return Press(Key.Space);
            Assert.That(Flow.Match.Bombs.Count(b => b.Owner == 0), Is.EqualTo(1));
            Assert.That(_game.Stage.BombSlots.Count(s => s.enabled), Is.EqualTo(Flow.Match.Bombs.Count), "置かれた玉の数だけ描く");
            yield return Ticks(3);
            Assert.That(Flow.Match.Bombs.Count(b => b.Owner == 0), Is.EqualTo(1), "押し続けても 2 個目は置かない");
        }

        [UnityTest]
        public IEnumerator 同じ向きの2つのキーは片方を離してももう片方で歩く()
        {
            yield return StartMatch();
            var me = Flow.Match!.Fighters[0];
            _keyboard.Hold(Key.D, Key.RightArrow);
            yield return Ticks(2);
            _keyboard.Hold(Key.RightArrow);
            yield return Ticks(1);
            var x = me.Body.X;
            yield return Ticks(3);
            Assert.That(me.Body.X, Is.GreaterThan(x));
            _keyboard.Hold();
            yield return Ticks(1);
        }

        [UnityTest]
        public IEnumerator 一時停止とフォーカス喪失で時計が止まり押していたキーを忘れる()
        {
            yield return StartMatch();
            _keyboard.Hold(Key.D);
            yield return Ticks(2);
            _keyboard.Hold();
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var tick = Flow.Match!.Tick;
            yield return Ticks(10);
            Assert.That(Flow.Match.Tick, Is.EqualTo(tick));
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));

            _keyboard.Hold(Key.D);
            yield return null;
            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return Ticks(5);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            _keyboard.Hold();
            yield return Press(Key.Enter);
            var x = Flow.Match.Fighters[0].Body.X;
            yield return Ticks(3);
            Assert.That(Flow.Match.Fighters[0].Body.X, Is.EqualTo(x), "喪失の前に押していたキーは押し直すまで効かない");
        }

        [UnityTest]
        public IEnumerator 連鎖の炎は同じTickに燃えるマスだけに十字で描く()
        {
            var config = _settings.ToConfig();
            Flow.MatchFactory = _ => HanabiCaptureScenario.ChainScene(config);
            yield return StartMatch();
            yield return Ticks(HanabiCaptureScenario.ChainTick);
            var match = Flow.Match!;
            Assert.That(match.Tick, Is.EqualTo(HanabiCaptureScenario.ChainTick));
            var detonated = 0;
            foreach (var e in match.Events)
            {
                if (e.Kind == MatchEventKind.Detonated) { detonated++; }
            }

            Assert.That(detonated, Is.EqualTo(3), "3 つが同じ Tick に破裂する");
            for (var cell = 0; cell < StageLayout.CellCount; cell++)
            {
                Assert.That(_game.Stage.Fires[cell].enabled, Is.EqualTo(match.Arena.IsBurning(cell)), $"マス {cell}");
            }

            var wall = match.Arena.Index(13, 7);
            Assert.That(match.Arena.IsBreaking(wall), Is.True);
            Assert.That(_game.Stage.Blocks[wall].color.g, Is.LessThan(1f), "燃えて崩れる木箱は赤く");
            Assert.That(match.Arena.IsBurning(match.Arena.Index(14, 7)), Is.False, "外周の向こうへ行かない");
            Flow.MatchFactory = null;
        }

        [UnityTest]
        public IEnumerator やられたら観戦しEnterで早送りして結果からタイトルへ戻ると起動直後と同じ表示()
        {
            var config = _settings.ToConfig();
            Flow.MatchFactory = _ => HanabiCaptureScenario.ChainScene(config);
            yield return StartMatch();
            yield return Ticks(HanabiCaptureScenario.HumanDownTick);
            Assert.That(Flow.IsSpectating, Is.True);
            StringAssert.Contains("観戦中", Text("status"));
            yield return Press(Key.Enter);
            Assert.That(Flow.FastForward, Is.True);
            for (var i = 0; i < 20000 && Flow.Screen != FlowScreen.Result; i++) { Flow.StepTicks(1); }
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);
            Assert.That(Text("outcome"), Is.EqualTo("負け"));
            StringAssert.Contains("4 位", Text("detail"));
            Flow.MatchFactory = null;

            yield return Press(Key.S);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            for (var cell = 0; cell < StageLayout.CellCount; cell++)
            {
                var pillar = Arena.IsStandardPillar(StageLayout.Width, StageLayout.Height, cell % StageLayout.Width, cell / StageLayout.Width);
                Assert.That(_game.Stage.Blocks[cell].enabled, Is.EqualTo(pillar), $"マス {cell}");
                Assert.That(_game.Stage.Fires[cell].enabled, Is.False);
            }

            foreach (var b in _game.Stage.BombSlots) { Assert.That(b.enabled, Is.False); }
            for (var s = 0; s < Match.Seats; s++)
            {
                Assert.That(_game.Stage.FighterRenderers[s].enabled, Is.True);
                Assert.That(_game.Stage.FighterRenderers[s].color, Is.EqualTo(Color.white));
            }

            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator 操縦役のキー入力だけで1試合を決着させ再戦できる()
        {
            yield return Press(Key.Enter);
            var pilot = new Pilot(_settings.ToCpu().Strong);
            var held = new HashSet<Key>();
            var placed = 0;
            for (var t = 0; t < 8000 && Flow.Screen == FlowScreen.Playing; t++)
            {
                var bomb = false;
                pilot.Drive(Flow, intent =>
                {
                    var key = intent.Button switch
                    {
                        InputButton.Up => Key.W,
                        InputButton.Down => Key.S,
                        InputButton.Left => Key.A,
                        InputButton.Right => Key.D,
                        _ => Key.Space,
                    };
                    if (intent.Button == InputButton.Bomb) { bomb = true; }
                    else if (intent.Pressed) { held.Add(key); }
                    else { held.Remove(key); }
                });

                var keys = new List<Key>(held);
                if (bomb) { keys.Add(Key.Space); }
                _keyboard.Hold(keys.ToArray());
                yield return null;
                if (bomb)
                {
                    _keyboard.Hold(new List<Key>(held).ToArray());
                    yield return null;
                }

                var before = Flow.Cues.Place;
                Flow.StepTicks(1);
                if (Flow.Match != null && Flow.Cues.Place > before)
                {
                    foreach (var e in Flow.Match.Events)
                    {
                        if (e.Kind == MatchEventKind.BombPlaced && e.Seat == 0) { placed++; }
                    }
                }
            }

            _keyboard.Hold();
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "決着して結果へ");
            Assert.That(placed, Is.GreaterThan(0), "人間の席がキーで花火玉を置いた");
            Assert.That(Flow.Outcome, Is.Not.Null);
            var seed = Flow.MatchSeed;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.MatchSeed, Is.Not.EqualTo(seed), "再戦は新しいシード");
        }

        [UnityTest]
        public IEnumerator タイトルから遊び方と強さと終了を選べる()
        {
            yield return Press(Key.S);
            yield return Press(Key.D);
            Assert.That(Flow.Level, Is.EqualTo(CpuLevel.Strong));
            StringAssert.Contains("強い", Hud.Q<Label>("title-row-1-label").text);
            yield return Press(Key.S);
            yield return Press(Key.Space);
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Press(Key.W);
            yield return Press(Key.Enter);
            Assert.That(_quits, Is.EqualTo(1));
        }

        private void PrepareFinish()
        {
            Flow.MatchFactory = _ => HanabiCaptureScenario.ChainScene(_settings.ToConfig());
            var start = HanabiGame.Now;
            Flow.Press(InputButton.Confirm, time: start);
            Flow.Advance(start);
            for (var i = 0; i < 20000 && Flow.FinishTicks > 1; i++) { Flow.StepTicks(1); }
        }

        [UnityTest]
        public IEnumerator UnrenderedResultCannotReplay()
        {
            PrepareFinish();
            _game.Render();
            Flow.StepTicks(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.False);
            _keyboard.Hold(Key.Space);
            yield return null;
            Flow.FlushIntents();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);
        }

        [UnityTest]
        public IEnumerator ResultBoundary([Values(Key.Space, Key.J, Key.Enter, Key.NumpadEnter)] Key key)
        {
            PrepareFinish();
            Assert.That(Flow.FinishTicks, Is.EqualTo(1));
            _game.Render();
            yield return new WaitForSecondsRealtime(.05f);
            _keyboard.Hold(key);
            yield return null;
            Flow.Advance(HanabiGame.Now);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Flow.MatchSerial, Is.EqualTo(1));
            _game.Render();
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(key);
            Flow.Advance(HanabiGame.Now);
            Assert.That(Flow.MatchSerial, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator LateConfirmCannotResumeAfterFocus()
        {
            yield return StartMatch();
            var old = HanabiGame.Now;
            _game.SendMessage("OnApplicationFocus", false);
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            _keyboard.HoldAt(old, Key.Enter);
            yield return null;
            Flow.Advance(HanabiGame.Now);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _keyboard.Hold();
            yield return null;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }
    }
}
