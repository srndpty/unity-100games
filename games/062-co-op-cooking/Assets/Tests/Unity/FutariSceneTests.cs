#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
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
    /// 入力は仮想キーボードから送り、確かめたい処理をテスト側から呼ばない（013）。最初のシードは固定。
    /// </summary>
    public sealed class FutariSceneTests
    {
        private const string SceneName = "Futari";

        private static readonly Dictionary<InputButton, Key>[] Keys =
        {
            new()
            {
                [InputButton.Up] = Key.W,
                [InputButton.Right] = Key.D,
                [InputButton.Down] = Key.S,
                [InputButton.Left] = Key.A,
                [InputButton.Grab] = Key.F,
                [InputButton.Work] = Key.G,
            },
            new()
            {
                [InputButton.Up] = Key.UpArrow,
                [InputButton.Right] = Key.RightArrow,
                [InputButton.Down] = Key.DownArrow,
                [InputButton.Left] = Key.LeftArrow,
                [InputButton.Grab] = Key.Period,
                [InputButton.Work] = Key.Slash,
            },
        };

        private readonly HashSet<Key> _held = new();
        private TestKeyboard _keyboard = null!;
        private FutariSettings _settings = null!;
        private FutariGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<FutariSettings>();
            FutariGame.SetOverridesForTests(5, _settings);
            _quits = 0;
            FutariGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _held.Clear();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            FutariGame.SetOverridesForTests(null, null);
            FutariGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<FutariGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private CookFlow Flow => _game.Flow;

        private FutariStage Stage => _game.Stage;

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

        /// <summary>意図を仮想キーボードのキーの状態に変える（押下・解放を順に積む。同じフレームに押して離すと両方届く）。</summary>
        private void SendAsKeys(Intent intent)
        {
            var key = Keys[intent.Player][intent.Button];
            if (intent.Pressed) { _held.Add(key); }
            else { _held.Remove(key); }
            _keyboard.Hold(new List<Key>(_held).ToArray());
        }

        /// <summary>タイトルから始めて、よーいを抜けたキッチン。</summary>
        private IEnumerator StartMatch(bool solo)
        {
            if (solo) { yield return Press(Key.S); }
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Ready));
            Assert.That(Visible("ready"), Is.True);
            yield return Ticks(_settings.ReadyTicks);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Kitchen));
        }

        /// <summary>Stage の描画が Core の状態と一致するか（台の物・皿の中身・ゲージ・警告、人物の位置と手の物）。</summary>
        private void CheckStage(Shift s)
        {
            for (var i = 0; i < s.Stations.Count; i++)
            {
                var item = s.Stations[i].Item;
                var r = Stage.Items[i];
                Assert.That(r.enabled, Is.EqualTo(!item.IsEmpty), $"台 {i} の物");
                if (item.IsFood) { Assert.That(r.sprite, Is.SameAs(Stage.FoodSprite(item.Node))); }
                if (item.IsPlate) { Assert.That(r.sprite, Is.SameAs(Stage.PlateSprite)); }
                for (var k = 0; k < PlateItems.Capacity; k++)
                {
                    var on = item.IsPlate && k < item.Plate.Count;
                    var part = Stage.Parts[(i * PlateItems.Capacity) + k];
                    Assert.That(part.enabled, Is.EqualTo(on), $"台 {i} の皿の中身 {k}");
                    if (on) { Assert.That(part.sprite, Is.SameAs(Stage.FoodSprite(item.Plate[k]))); }
                }

                var next = item.IsFood ? s.Book.Next(item.Node) : null;
                var burning = next != null && next.Value.Station == StationKind.Stove && s.Stations[i].Kind == StationKind.Stove && s.Book.IsWaste(next.Value.To);
                Assert.That(Stage.Warns[i].enabled, Is.EqualTo(burning), $"台 {i} の焦げの警告");
                if (Stage.GaugeFills[i].enabled)
                {
                    var p = s.ProgressPermille(item) / 1000f;
                    Assert.That(Stage.GaugeFills[i].transform.localScale.x, Is.EqualTo(FutariStage.GaugeWidth * p).Within(1e-4f), $"台 {i} のゲージ");
                }
            }

            for (var c = 0; c < 2; c++)
            {
                var chef = s.Chefs[c];
                Assert.That((Stage.Chefs[c].transform.localPosition - StageLayout.ChefCenter(chef.Body)).sqrMagnitude, Is.LessThan(1e-8f), $"人物 {c} の位置");
                Assert.That(Stage.Hands[c].enabled, Is.EqualTo(!chef.Hand.IsEmpty), $"人物 {c} の手の物");
            }
        }

        [UnityTest]
        public IEnumerator StageMatchesThePrefabAndTitleShows()
        {
            Assert.That(Stage.Mismatch(), Is.Null);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(Stage.Chefs[0].enabled, Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TwoPlayersMoveWithTheirOwnKeysAtTheSameTime()
        {
            yield return StartMatch(false);
            var s = Flow.Shift!;
            var a = s.Chefs[0].Body;
            var b = s.Chefs[1].Body;
            _keyboard.Hold(Key.W, Key.LeftArrow);
            yield return Ticks(10);
            Assert.That(s.Chefs[0].Body.Y, Is.GreaterThan(a.Y), "1P は W で上へ");
            Assert.That(s.Chefs[0].Body.X, Is.EqualTo(a.X));
            Assert.That(s.Chefs[1].Body.X, Is.LessThan(b.X), "2P は ← で左へ");
            Assert.That(s.Chefs[1].Body.Y, Is.EqualTo(b.Y));
            _keyboard.Hold();
            yield return Ticks(2);
            var y = s.Chefs[0].Body.Y;
            yield return Ticks(5);
            Assert.That(s.Chefs[0].Body.Y, Is.EqualTo(y), "離したら止まる");
            CheckStage(s);
        }

        [UnityTest]
        public IEnumerator RefusalReasonAppearsInThatPlayersLine()
        {
            yield return StartMatch(false);
            yield return Press(Key.Period);
            yield return Ticks(1);
            Assert.That(Text("notice-1"), Is.EqualTo(CookFlow.RefusalText(Refusal.NoStation)));
            Assert.That(Text("notice-0"), Is.Empty);
        }

        [UnityTest]
        public IEnumerator TwoPilotsThroughTheKeyboardServeEveryRecipe()
        {
            yield return StartMatch(false);
            var s = Flow.Shift!;
            var brigade = new Brigade();
            var bots = new[] { new ChefBot(0, brigade), new ChefBot(1, brigade) };
            var pilots = new[] { new KeyPilot(0), new KeyPilot(1) };
            var served = new int[3];
            var sawPlate = false;
            var sawGauge = false;
            var sawWarn = false;
            for (var i = 0; i < 20_000 && Flow.Screen == FlowScreen.Kitchen; i++)
            {
                for (var p = 0; p < 2; p++)
                {
                    foreach (var it in pilots[p].Diff(bots[p].Next(s))) { SendAsKeys(it); }
                }

                yield return null;
                Flow.StepTicks(1);
                foreach (var e in s.Events)
                {
                    if (e.Kind == ShiftEventKind.Served) { served[s.History[e.Order].Recipe]++; }
                }

                if (i % 15 == 0)
                {
                    _game.Render();
                    CheckStage(s);
                    foreach (var p in Stage.Parts) { sawPlate |= p.enabled; }
                    foreach (var g in Stage.GaugeFills) { sawGauge |= g.enabled; }
                    foreach (var w in Stage.Warns) { sawWarn |= w.enabled; }
                    Assert.That(_game.Hud!.VisibleCards, Is.EqualTo(Math.Min(FutariHud.OrderCards, s.PendingOrders().Count)));
                }
            }

            _held.Clear();
            _keyboard.Hold();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Finish));
            Assert.That(served, Is.All.GreaterThanOrEqualTo(1), "3 レシピそれぞれを出す");
            Assert.That(s.Succeeded, Is.True, $"得点 {s.Score}");
            Assert.That(sawPlate && sawGauge && sawWarn, Is.True, $"皿の中身 {sawPlate}・ゲージ {sawGauge}・焦げの警告 {sawWarn} を描いた");
            Assert.That(bots[0].Failures, Is.Empty, string.Join(" / ", bots[0].Failures));
            Assert.That(bots[1].Failures, Is.Empty, string.Join(" / ", bots[1].Failures));

            yield return Ticks(_settings.FinishTicks);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);

            // 結果の注文履歴が Core の履歴と一致し、点の合計が得点
            long sum = 0;
            var lines = new List<string>();
            foreach (var o in s.History)
            {
                sum += o.Points;
                lines.Add(FutariHud.HistoryLine(s, o));
            }

            Assert.That(sum, Is.EqualTo(s.Score));
            var text = _game.Hud!.HistoryText;
            for (var i = 0; i < Math.Min(lines.Count, FutariHud.HistoryRows * 2); i++) { StringAssert.Contains(lines[i], text); }
            StringAssert.Contains($"得点 {s.Score}", Text("detail"));
        }

        [UnityTest]
        public IEnumerator SoloModeLetsTheCpuPartnerCookAndReplays()
        {
            _settings.DurationTicks = 60 * 60;
            yield return LoadScene();
            yield return StartMatch(true);
            var s = Flow.Shift!;
            Assert.That(Flow.Mode, Is.EqualTo(TeamMode.Solo));
            var start = s.Chefs[0].Body;

            // 2P のキーはキッチンで使わない（CPU が動かす）。1P は止まったまま
            _keyboard.Hold(Key.UpArrow);
            yield return Ticks(1);
            _keyboard.Hold();
            for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Kitchen; i++)
            {
                yield return null;
                Flow.StepTicks(1);
            }

            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Finish));
            Assert.That(s.Chefs[0].Body, Is.EqualTo(start), "1P は動かしていない");
            Assert.That(s.Score, Is.GreaterThan(0), "CPU の相方が料理を出す");
            Assert.That(Flow.Bot.Failures, Is.Empty);
            StringAssert.StartsWith("2P ／ CPU", Text("keys-1"));
            yield return Ticks(_settings.FinishTicks);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Ready));
            Assert.That(Flow.Shift!.Seed, Is.Not.EqualTo(s.Seed), "もう一度は新しいシード");
            Assert.That(Flow.Mode, Is.EqualTo(TeamMode.Solo));
        }

        [UnityTest]
        public IEnumerator PauseAndFocusLossStopTheClock()
        {
            yield return StartMatch(false);
            var s = Flow.Shift!;
            _keyboard.Hold(Key.D);
            yield return Ticks(3);

            // D を押したまま Esc で一時停止し、押したまま Enter で再開する
            _keyboard.Hold(Key.D, Key.Escape);
            yield return null;
            _keyboard.Hold(Key.D);
            yield return Ticks(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var tick = s.Tick;
            yield return Ticks(30);
            Assert.That(s.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            _keyboard.Hold(Key.D, Key.Enter);
            yield return null;
            _keyboard.Hold(Key.D);
            yield return Ticks(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Kitchen));
            var x = s.Chefs[0].Body.X;
            yield return Ticks(3);
            Assert.That(s.Chefs[0].Body.X, Is.EqualTo(x), "一時停止の前に押していた移動は押し直すまで効かない");

            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return Ticks(10);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
        }

        [UnityTest]
        public IEnumerator ReturningToTitleLooksLikeStartup()
        {
            var startPositions = new[] { Stage.Chefs[0].transform.localPosition, Stage.Chefs[1].transform.localPosition };
            var startSprites = new[] { Stage.Chefs[0].sprite, Stage.Chefs[1].sprite };
            yield return StartMatch(false);
            var s = Flow.Shift!;
            var brigade = new Brigade();
            var bot = new ChefBot(0, brigade);
            var pilot = new KeyPilot(0);
            for (var i = 0; i < 900; i++)
            {
                foreach (var it in pilot.Diff(bot.Next(s))) { SendAsKeys(it); }
                yield return null;
                Flow.StepTicks(1);
            }

            _held.Clear();
            _keyboard.Hold();
            yield return Ticks(1);
            yield return Press(Key.Escape);
            yield return Press(Key.S);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            _game.Render();
            for (var c = 0; c < 2; c++)
            {
                Assert.That(Stage.Chefs[c].transform.localPosition, Is.EqualTo(startPositions[c]));
                Assert.That(Stage.Chefs[c].sprite, Is.SameAs(startSprites[c]));
                Assert.That(Stage.Hands[c].enabled, Is.False);
                Assert.That(Stage.Cursors[c].enabled, Is.False);
            }

            foreach (var r in Stage.Items) { Assert.That(r.enabled, Is.False); }
            foreach (var r in Stage.Parts) { Assert.That(r.enabled, Is.False); }
            foreach (var r in Stage.Warns) { Assert.That(r.enabled, Is.False); }
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
        }

        [UnityTest]
        public IEnumerator QuitFromTheTitle()
        {
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(_quits, Is.EqualTo(1));
        }
    }
}
