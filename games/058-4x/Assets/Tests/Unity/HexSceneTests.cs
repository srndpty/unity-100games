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
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class HexSceneTests
    {
        private const string SceneName = "Hexa";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private HexSettings _settings = null!;
        private HexGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HexSettings>();
            _settings.AiStepTicks = 0;
            _settings.FinishTicks = 5;
            HexGame.SetOverridesForTests(3, _settings);
            _quits = 0;
            HexGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HexGame.SetOverridesForTests(null, null);
            HexGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HexGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private MatchFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        /// <summary>描いてレイアウトを済ませる。</summary>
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
            for (var i = 0; i < ticks; i++)
            {
                yield return null;
                Flow.StepTicks(1);
            }

            yield return Frames(2);
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>パネルの点を画面の点にする（HexGame.PanelPoint の逆。拡縮と平行移動を 2 点から求める）。</summary>
        private Vector2 ScreenOf(Vector2 panel)
        {
            var p = Hud.panel;
            var o = RuntimePanelUtils.ScreenToPanel(p, Vector2.zero);
            var a = RuntimePanelUtils.ScreenToPanel(p, new Vector2(100f, 100f));
            var down = new Vector2((panel.x - o.x) * 100f / (a.x - o.x), (panel.y - o.y) * 100f / (a.y - o.y));
            return new Vector2(down.x, Screen.height - down.y);
        }

        private Vector2 ScreenOfTile(int tile) => _game.ViewCamera.WorldToScreenPoint(HexLayout.Center(tile));

        /// <summary>マウスでマスをクリックして 1 Tick 進める。</summary>
        private IEnumerator ClickTile(int tile, bool right = false)
        {
            var p = ScreenOfTile(tile);
            Assert.That(_game.BoardTileAt(p), Is.EqualTo(tile), $"マス {tile} が画面で押せる");
            yield return _mouse.Click(p, right);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>マウスで HUD のボタンを押して 1 Tick 進める。</summary>
        private IEnumerator ClickButton(string name)
        {
            yield return Frames(1);
            var center = _game.Hud!.ButtonCenter(name);
            Assert.That(center, Is.Not.Null, $"ボタン {name} が見えている");
            yield return _mouse.Click(ScreenOf(center!.Value));
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>全て草原の盤：人間の開拓者（4,4）・戦士（3,6）、AI の都市（13,5）と戦士（12,3）。</summary>
        private Match Field(int seed)
        {
            var t = new Terrain[160];
            for (var i = 0; i < t.Length; i++) { t[i] = Terrain.Grassland; }
            var m = Match.Custom(_settings.ToConfig(), t, seed: seed);
            m.Place(0, Item.Settler, (4 * 16) + 4);
            m.Place(0, Item.Warrior, (6 * 16) + 3);
            m.PlaceCity(1, (5 * 16) + 13, pop: 2);
            m.Place(1, Item.Warrior, (3 * 16) + 12);
            m.Start();
            return m;
        }

        [UnityTest]
        public IEnumerator Stageは生成と同じ構成で画面の点とマスの変換は往復しタイトルは飾りの地図だけ()
        {
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            for (var t = 0; t < 160; t++)
            {
                var c = HexLayout.Center(t);
                Assert.That(HexLayout.TileAt(c), Is.EqualTo(t));
                for (var d = 0; d < 6; d++)
                {
                    var a = (d * 60f) + 30f;
                    var inner = c + (new Vector3(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad), 0f) * HexLayout.Size * 0.8f);
                    Assert.That(HexLayout.TileAt(inner), Is.EqualTo(t), $"マス {t} の内側");
                }
            }

            Assert.That(HexLayout.TileAt(new Vector2(-200f, 500f)), Is.EqualTo(-1));
            foreach (var u in _game.Stage.UnitRenderers) { Assert.That(u.enabled, Is.False); }
            foreach (var c in _game.Stage.CityRenderers) { Assert.That(c.enabled, Is.False); }
            Debug.Log($"[画面] {Screen.width} × {Screen.height}");
            yield return null;
        }

        [UnityTest]
        public IEnumerator マウスでタイトルから始め部隊を選んで動かし都市を建て生産と研究を選ぶ()
        {
            Flow.MatchFactory = Field;
            yield return ClickButton("title-row-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "タイトルの「対戦を始める」をクリック");
            var m = Flow.Match!;
            var warrior = m.UnitAt((6 * 16) + 3)!;
            yield return ClickTile(warrior.Tile);
            Assert.That(Flow.SelectedUnit, Is.EqualTo(warrior.Id));
            Assert.That(_game.Stage.Highlights[(6 * 16) + 4].enabled, Is.True, "行ける所を青く");
            yield return ClickTile((6 * 16) + 4);
            Assert.That(warrior.Tile, Is.EqualTo((6 * 16) + 4), "青いマスをクリックで移動");
            yield return ClickTile((6 * 16) + 4, right: true);
            Assert.That(Flow.SelectedUnit, Is.EqualTo(-1), "右クリックで選択を外す");

            var settler = m.UnitAt((4 * 16) + 4)!;
            yield return ClickTile(settler.Tile);
            yield return ClickButton("found");
            var city = m.CityAt((4 * 16) + 4);
            Assert.That(city, Is.Not.Null, "「都市を建てる」で都市");
            Assert.That(Flow.SelectedCity, Is.EqualTo(city!.Id));
            Assert.That(Visible("production"), Is.True);

            yield return ClickButton("item-2"); // 弓兵：研究前
            Assert.That(city.Production, Is.EqualTo(Item.None));
            StringAssert.Contains("研究していません", Hud.Q<Label>("log-lines").text, "理由を出す");
            yield return ClickButton("item-1"); // 戦士
            Assert.That(city.Production, Is.EqualTo(Item.Warrior));
            yield return ClickButton("tech-1"); // 弓術
            Assert.That(m.Civs[0].Research, Is.EqualTo(Tech.Archery));
            StringAssert.Contains("弓術", Hud.Q<Label>("research").text);

            yield return ClickButton("end-turn");
            for (var i = 0; i < 200 && !Flow.IsHumanTurn; i++) { yield return Ticks(1); }
            Assert.That(Flow.IsHumanTurn, Is.True);
            Assert.That(m.Turn, Is.EqualTo(2), "AI の手番の後に人間の番");
            Flow.MatchFactory = null;
        }

        [UnityTest]
        public IEnumerator 霧の中の敵は描かず描いた物は全て見えている範囲()
        {
            Flow.MatchFactory = Field;
            yield return Press(Key.Enter);
            var m = Flow.Match!;
            var view = Flow.View!;
            Assert.That(m.IsVisible(0, (3 * 16) + 12), Is.False, "AI の戦士は霧の中");
            var hiddenEnemy = m.UnitAt((3 * 16) + 12)!;
            for (var i = 0; i < HexStage.UnitSlots; i++)
            {
                var id = _game.Stage.DrawnUnits[i];
                Assert.That(id, Is.Not.EqualTo(hiddenEnemy.Id), "霧の中の部隊を描かない");
                if (id < 0) { continue; }
                var u = m.FindUnit(id)!;
                Assert.That(u.Owner == 0 || m.IsVisible(0, u.Tile), Is.True);
            }

            foreach (var tile in _game.Stage.DrawnCities)
            {
                if (tile >= 0) { Assert.That(m.IsExplored(0, tile), Is.True, "知っている都市だけ"); }
            }

            Assert.That(System.Array.IndexOf(_game.Stage.DrawnCities, (5 * 16) + 13), Is.EqualTo(-1), "見ていない AI の都市を描かない");
            for (var t = 0; t < 160; t++)
            {
                var fog = _game.Stage.Tiles[t].sprite == _game.Stage.FogSprite;
                Assert.That(fog, Is.EqualTo(!view.IsExplored(t)), $"マス {t}：探索していなければ霧");
            }
        }

        [UnityTest]
        public IEnumerator 一時停止とフォーカス喪失で止まり戻った直後のクリックを捨てる()
        {
            Flow.MatchFactory = Field;
            yield return Press(Key.Enter);
            Assert.That(Flow.SelectedUnit, Is.GreaterThanOrEqualTo(0));
            yield return Press(Key.Escape);
            Assert.That(Flow.SelectedUnit, Is.EqualTo(-1), "最初の Esc は選択を外す");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return ClickButton("pause-row-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "クリックで再開");

            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var warrior = Flow.Match!.UnitAt((6 * 16) + 3)!;
            yield return ClickTile(warrior.Tile);
            Assert.That(Flow.SelectedUnit, Is.Not.EqualTo(warrior.Id), "戻った直後のクリック（窓を選び直すクリック）は捨てる");
            yield return ClickTile(warrior.Tile);
            Assert.That(Flow.SelectedUnit, Is.EqualTo(warrior.Id));
        }

        [UnityTest]
        public IEnumerator フォーカス復帰の後にHUDのボタンを押しても選び直しの1回は効かない()
        {
            Flow.MatchFactory = Field;
            yield return Press(Key.Enter);
            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return ClickButton("pause-row-" + MatchFlow.PauseTitle);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "窓を選び直す押下で対戦を捨てない");
            Assert.That(Flow.Match, Is.Not.Null);
            yield return ClickButton("pause-row-" + MatchFlow.PauseResume);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "次の押下は効く");
            var warrior = Flow.Match!.UnitAt((6 * 16) + 3)!;
            yield return ClickTile(warrior.Tile);
            Assert.That(Flow.SelectedUnit, Is.EqualTo(warrior.Id), "捨てるのは 1 回だけ");
        }

        [UnityTest]
        public IEnumerator 試合からタイトルへ戻ると起動直後と同じ表示()
        {
            var startup = new Sprite[160];
            for (var t = 0; t < 160; t++) { startup[t] = _game.Stage.Tiles[t].sprite; }
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return Press(Key.Enter); // 手番を終える
            for (var i = 0; i < 50 && !Flow.IsHumanTurn; i++) { yield return Ticks(1); }
            Assert.That(Visible("side"), Is.True);
            yield return Press(Key.Escape);
            if (Flow.Screen == FlowScreen.Playing) { yield return Press(Key.Escape); }
            yield return Press(Key.S);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            Assert.That(Visible("top"), Is.False);
            for (var t = 0; t < 160; t++)
            {
                Assert.That(_game.Stage.Tiles[t].sprite, Is.SameAs(startup[t]), $"マス {t}");
                Assert.That(_game.Stage.Tiles[t].color, Is.EqualTo(Color.white));
                Assert.That(_game.Stage.Highlights[t].enabled, Is.False);
            }

            foreach (var u in _game.Stage.UnitRenderers) { Assert.That(u.enabled, Is.False); }
            foreach (var c in _game.Stage.CityRenderers) { Assert.That(c.enabled, Is.False); }
            foreach (var r in _game.Stage.Ruins) { Assert.That(r.enabled, Is.False); }
            for (var i = 0; i < HexStage.CitySlots; i++) { Assert.That(Hud.Q("city-" + i).resolvedStyle.display, Is.EqualTo(DisplayStyle.None)); }
        }

        /// <summary>操縦役の意図を、仮想マウス（盤のマス・HUD のボタン）とキーに変えて送る。画面の外・HUD の下のマスは意図のまま送る（その数を返す）。</summary>
        private IEnumerator Send(Intent intent, int[] direct)
        {
            switch (intent.Kind)
            {
                case IntentKind.Click:
                    var p = ScreenOfTile(intent.Tile);
                    if (_game.BoardTileAt(p) == intent.Tile)
                    {
                        yield return _mouse.Click(p, intent.Right);
                    }
                    else
                    {
                        direct[0]++;
                        Flow.Enqueue(intent);
                    }

                    break;
                case IntentKind.Ui:
                    var name = intent.Action switch
                    {
                        UiAction.EndTurn => "end-turn",
                        UiAction.NextUnit => "next",
                        UiAction.Found => "found",
                        UiAction.Produce => "item-" + System.Array.IndexOf(new[] { Item.Settler, Item.Warrior, Item.Archer, Item.Horseman, Item.Swordsman, Item.Catapult, Item.Granary, Item.Library, Item.Walls }, intent.Item),
                        UiAction.Research => "tech-" + (int)intent.Tech,
                        _ => "",
                    };
                    var center = _game.Hud!.ButtonCenter(name);
                    Assert.That(center, Is.Not.Null, $"ボタン {name}");
                    yield return _mouse.Click(ScreenOf(center!.Value));
                    break;
                default:
                    Flow.Enqueue(intent);
                    break;
            }
        }

        [UnityTest]
        public IEnumerator 操縦役のマウス入力で30ターンを結果まで遊び再戦できる()
        {
            yield return Press(Key.Enter);
            var pilot = new Pilot(_settings.ToAi());
            var intents = new List<Intent>();
            var direct = new int[1];
            var sent = 0;
            var renders = new List<double>();
            var watch = new Stopwatch();
            for (var i = 0; i < 30000 && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Drive(Flow, intents.Add);
                foreach (var x in intents)
                {
                    sent++;
                    yield return Send(x, direct);
                }

                intents.Clear();
                Flow.StepTicks(1);
                var redraws = _game.Stage.Redraws;
                watch.Restart();
                _game.Render();
                watch.Stop();
                if (_game.Stage.Redraws > redraws) { renders.Add(watch.Elapsed.TotalMilliseconds); }
                yield return null;
            }

            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "結果へ");
            var m = Flow.Match!;
            Assert.That(m.IsOver, Is.True);
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.Q<Label>("outcome").text, Is.Not.Empty);
            var mine = 0;
            foreach (var c in m.Cities) { mine += c.Owner == 0 ? 1 : 0; }
            Assert.That(mine, Is.GreaterThanOrEqualTo(2), "マウスの操作で都市を増やした");
            Assert.That(direct[0], Is.LessThan(sent / 5), "ほとんどのクリックは仮想マウスで画面から送った");
            renders.Sort();
            Debug.Log($"[計測] 盤と HUD の描き直し {renders.Count} 回 p50={renders[renders.Count / 2]:F2} p95={renders[(int)(renders.Count * 0.95)]:F2} 最大={renders[renders.Count - 1]:F2} ms／意図 {sent}（画面の外で直接 {direct[0]}）／ターン {m.Turn}・滅亡 {m.ByElimination}・勝者 {m.Winner}・都市 {mine}・技術 {m.Civs[0].KnownCount}");

            var seed = Flow.MatchSeed;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.MatchSeed, Is.Not.EqualTo(seed), "再戦は新しいシード");
        }

        [UnityTest]
        public IEnumerator タイトルから遊び方と終了を選べる()
        {
            yield return ClickButton("title-row-" + MatchFlow.TitleHowTo);
            Assert.That(Visible("howto"), Is.True);
            yield return ClickButton("howto");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return ClickButton("title-row-" + MatchFlow.TitleQuit);
            Assert.That(_quits, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator 観戦は霧の無い盤で両方の文明をAIが進めEscで止まる()
        {
            Flow.MatchFactory = Field;
            yield return ClickButton("title-row-" + MatchFlow.TitleWatch);
            Assert.That(Flow.Spectating, Is.True);
            Assert.That(Visible("banner"), Is.True, "AI の番の帯");
            var m = Flow.Match!;
            var hiddenEnemy = m.UnitAt((3 * 16) + 12)!;
            Assert.That(m.IsVisible(0, hiddenEnemy.Tile), Is.False, "赤の国からは霧の中");
            Assert.That(System.Array.IndexOf(_game.Stage.DrawnUnits, hiddenEnemy.Id), Is.GreaterThanOrEqualTo(0), "観戦は霧の中の部隊も描く");
            for (var t = 0; t < 160; t++) { Assert.That(_game.Stage.Tiles[t].sprite, Is.Not.SameAs(_game.Stage.FogSprite), $"マス {t} に霧を描かない"); }

            var hash = m.Hash();
            yield return ClickTile((4 * 16) + 3);
            yield return Press(Key.Enter);
            yield return Ticks(30);
            Assert.That(m.Hash(), Is.Not.EqualTo(hash), "AI が赤の国を進める");
            Assert.That(Flow.SelectedUnit, Is.EqualTo(-1), "観戦では選択しない");

            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            hash = m.Hash();
            yield return Ticks(60);
            Assert.That(m.Hash(), Is.EqualTo(hash), "一時停止の間は進まない");
        }

        /// <summary>計測（README に記録）：AI どうしの試合で、精算 1 回（EndTurn）と AI の手番 1 回の命令の時間を Mono で測る。</summary>
        [UnityTest]
        public IEnumerator 計測_精算とAIの手番()
        {
            var ends = new List<double>();
            var turns = new List<double>();
            var watch = new Stopwatch();
            for (var seed = 1; seed <= 4; seed++)
            {
                var m = Match.Create(_settings.ToConfig(), seed);
                var ais = new[] { new AiPlayer(_settings.ToAi()), new AiPlayer(_settings.ToAi()) };
                while (!m.IsOver)
                {
                    var civ = m.Active;
                    var think = 0.0;
                    for (var k = 0; k < MatchFlow.MaxAiCommands && !m.IsOver && m.Active == civ; k++)
                    {
                        watch.Restart();
                        var cmd = ais[civ].Next(new CivView(m, civ));
                        watch.Stop();
                        think += watch.Elapsed.TotalMilliseconds;
                        if (cmd.Kind == CommandKind.EndTurn)
                        {
                            watch.Restart();
                            m.EndTurn(civ);
                            watch.Stop();
                            ends.Add(watch.Elapsed.TotalMilliseconds);
                            break;
                        }

                        if (m.Apply(civ, cmd) != Rejection.None) { ais[civ].Rejected(cmd); }
                    }

                    turns.Add(think);
                }
            }

            ends.Sort();
            turns.Sort();
            Assert.That(ends.Count, Is.GreaterThan(100));
            Debug.Log($"[計測] 精算（EndTurn）{ends.Count} 回 p50={ends[ends.Count / 2]:F3} p95={ends[(int)(ends.Count * 0.95)]:F3} 最大={ends[ends.Count - 1]:F3} ms／AI の手番の考える時間 {turns.Count} 回 p50={turns[turns.Count / 2]:F2} p95={turns[(int)(turns.Count * 0.95)]:F2} 最大={turns[turns.Count - 1]:F2} ms");
            yield return null;
        }
    }
}
