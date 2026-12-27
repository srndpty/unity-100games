using System;
using System.Collections;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンを読み込み、仮想のキーボードで操作する。</summary>
    public sealed class LanternSceneTests
    {
        private TestKeyboard _keyboard;
        private LanternGame _game;

        [UnitySetUp]
        public IEnumerator Load()
        {
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("MireLantern");
            yield return null;
            _game = Object.FindAnyObjectByType<LanternGame>();
            for (int i = 0; i < 30 && _game.HudRoot == null; i++) { yield return null; }
            Assert.That(_game.HudRoot, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator Unload()
        {
            _keyboard.Dispose();
            yield return null;
        }

        private CrawlRun R => _game.Flow.Run;

        private LanternStage Stage => _game.Stage;

        private VisualElement Root => _game.HudRoot;

        private string Text(string name) => Root.Q<Label>(name).text;

        private bool IsShown(string name)
        {
            var display = Root.Q(name).style.display;
            return display.keyword == StyleKeyword.Undefined && display.value == DisplayStyle.Flex;
        }

        private IEnumerator StartGame()
        {
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        /// <summary>敵と品を除き、自機を 3×3 以上の部屋の中央に置く。</summary>
        private Vec2i QuietRoom()
        {
            R.ClearMonsters();
            for (int y = 0; y < R.Grid.Height; y++)
            {
                for (int x = 0; x < R.Grid.Width; x++) { R.SetItem(new Vec2i(x, y), null); }
            }

            foreach (var room in R.Grid.Rooms)
            {
                if (room.Width >= 5 && room.Height >= 3)
                {
                    R.Teleport(room.Center);
                    return room.Center;
                }
            }

            throw new InvalidOperationException("広い部屋がありません。");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds = 5f)
        {
            float limit = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < limit) { yield return null; }
            Assert.That(condition(), Is.True, "時間内に条件を満たさなかった");
        }

        private Vector3 PlayerLocal => Stage.Player.transform.localPosition;

        [UnityTest]
        public IEnumerator Scene_HasOneStageMatchingThePreview_AndShowsTheTitle()
        {
            yield return null;
            Assert.That(Object.FindObjectsByType<LanternStage>(FindObjectsInactive.Include), Has.Length.EqualTo(1));
            Assert.That(Stage.Mismatch(_game.Preview.Grid), Is.Null);
            Assert.That(Text("headline"), Is.EqualTo("MIRE LANTERN"));
            Assert.That(IsShown("stats"), Is.False, "タイトルでは数値を出さない");
            Assert.That(IsShown("log"), Is.False);
            Assert.That(Stage.VisibleMonsters, Is.EqualTo(0));
            Assert.That(PlayerLocal, Is.EqualTo(LanternStage.CellCenter(_game.Preview.Start, Stage.Height)));
        }

        [UnityTest]
        public IEnumerator SettingsAssetValidatesAndMatchesTheCodeDefaults()
        {
            yield return null;
            Assert.That(() => _game.Settings.Validate(), Throws.Nothing);
            var defaults = ScriptableObject.CreateInstance<LanternSettings>();
            try
            {
                Assert.That(JsonUtility.ToJson(_game.Settings), Is.EqualTo(JsonUtility.ToJson(defaults)), "コードの既定値を変えたら .asset も直す（024）");
            }
            finally
            {
                Object.Destroy(defaults);
            }
        }

        [UnityTest]
        public IEnumerator NumpadMovesThePlayerAndTheSpriteFollows()
        {
            yield return StartGame();
            var start = QuietRoom();
            yield return _keyboard.Tap(Key.Numpad6);
            Assert.That(R.Player.Position, Is.EqualTo(start + new Vec2i(1, 0)));
            yield return _keyboard.Tap(Key.Numpad1);
            Assert.That(R.Player.Position, Is.EqualTo(start + new Vec2i(0, 1)));
            yield return null;
            Assert.That(PlayerLocal, Is.EqualTo(LanternStage.CellCenter(R.Player.Position, Stage.Height)));
            Assert.That(Text("turns"), Does.StartWith("行動 2"));
        }

        [UnityTest]
        public IEnumerator ShiftArrowsMoveDiagonallyAndCtrlOnlyTurns()
        {
            yield return StartGame();
            var start = QuietRoom();
            _keyboard.Hold(Key.LeftShift);
            yield return null;
            _keyboard.Hold(Key.LeftShift, Key.UpArrow);
            yield return null;
            Assert.That(R.Player.Position, Is.EqualTo(start), "Shift と 1 キーでは動かない");
            _keyboard.Hold(Key.LeftShift, Key.UpArrow, Key.LeftArrow);
            yield return null;
            _keyboard.Hold();
            yield return null;
            Assert.That(R.Player.Position, Is.EqualTo(start + new Vec2i(-1, -1)));

            var actions = R.Player.Actions;
            _keyboard.Hold(Key.LeftCtrl);
            yield return null;
            _keyboard.Hold(Key.LeftCtrl, Key.Numpad3);
            yield return null;
            _keyboard.Hold();
            yield return null;
            Assert.That(R.Player.Facing, Is.EqualTo(Direction.SouthEast));
            Assert.That(R.Player.Actions, Is.EqualTo(actions), "向きを変えるだけ");
            Assert.That(Quaternion.Angle(Stage.Facing.transform.localRotation, LanternStage.FacingRotation(Direction.SouthEast)), Is.LessThan(.01f));
        }

        [UnityTest]
        public IEnumerator HoldingAnArrowWalksRepeatedlyAndReleasingStops()
        {
            yield return StartGame();
            QuietRoom();
            var room = R.Grid.Rooms[R.Grid.RoomAt(R.Player.Position)];
            R.Teleport(new Vec2i(room.X0, room.Center.Y));
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => R.Player.Actions >= 3);
            _keyboard.Hold();
            yield return null;
            var after = R.Player.Actions;
            yield return new WaitForSecondsRealtime(.5f);
            Assert.That(R.Player.Actions, Is.EqualTo(after), "離したら止まる");
        }

        [UnityTest]
        public IEnumerator BumpingAWallMovesNobody()
        {
            yield return StartGame();
            QuietRoom();
            var room = R.Grid.Rooms[R.Grid.RoomAt(R.Player.Position)];
            R.Teleport(new Vec2i(room.X0, room.Y0));
            var m = R.AddMonster(MonsterKind.Skitter, new Vec2i(room.X1, room.Y1));
            R.Refresh();
            var before = (R.Hash(), m.Position, R.Scheduler.Now);
            yield return _keyboard.Tap(Key.Numpad7);
            yield return _keyboard.Tap(Key.UpArrow);
            Assert.That((R.Hash(), m.Position, R.Scheduler.Now), Is.EqualTo(before));
            yield return _keyboard.Tap(Key.Space);
            Assert.That(m.Position, Is.Not.EqualTo(before.Position), "足踏みなら敵が動く");
        }

        [UnityTest]
        public IEnumerator MonstersOutsideTheViewAreNotDrawnAndTerrainIsRemembered()
        {
            yield return StartGame();
            var home = QuietRoom();
            Vec2i far = default;
            foreach (var room in R.Grid.Rooms)
            {
                var c = room.Center;
                var seen = new bool[R.Grid.Width * R.Grid.Height];
                Fov.Compute(R.Grid, c, R.Config.ViewRadius, seen);
                // 開始位置から見た部屋は既知なので、一度も見ていない部屋を選ぶ（シードによっては開始時に見えている）。
                if (!seen[R.Grid.Index(home)] && !R.IsVisible(c) && !R.Known.IsSeen(c)) { far = c; }
            }

            Assert.That(far, Is.Not.EqualTo(default(Vec2i)), "一度も見ていない部屋がある");

            var golem = R.AddMonster(MonsterKind.Golem, far);
            golem.SleepTurns = 1000;
            R.Refresh();
            yield return null;
            Assert.That(Stage.VisibleMonsters, Is.EqualTo(0));
            Assert.That(Stage.Terrain.GetTile(LanternStage.Cell(far, Stage.Height)), Is.Null, "見ていない地形は描かない");

            // 近づくと描かれ、離れると消える（地形は記憶の色で残る）。一度出してから消えることを確かめる（038）。
            R.Teleport(far + new Vec2i(1, 0) == far ? far : NeighborOf(far));
            yield return null;
            Assert.That(Stage.VisibleMonsters, Is.EqualTo(1));
            Assert.That(Stage.MonsterRenderers[0].enabled, Is.True);
            Assert.That(Stage.MonsterRenderers[0].sprite, Is.EqualTo(Stage.MonsterSprite(MonsterKind.Golem)));
            R.Teleport(home);
            yield return null;
            Assert.That(Stage.VisibleMonsters, Is.EqualTo(0));
            Assert.That(Stage.MonsterRenderers[0].enabled, Is.False);
            var cell = LanternStage.Cell(far, Stage.Height);
            Assert.That(Stage.Terrain.GetTile(cell), Is.Not.Null);
            Assert.That(Stage.Terrain.GetColor(cell), Is.EqualTo(LanternStage.Remembered));
        }

        private Vec2i NeighborOf(Vec2i p)
        {
            for (int d = 0; d < Directions.Count; d++)
            {
                var q = p + ((Direction)d).Offset();
                if (R.Grid.IsWalkable(q) && R.MonsterAt(q) == null) { return q; }
            }

            throw new InvalidOperationException("隣が空いていません。");
        }

        [UnityTest]
        public IEnumerator InventoryKeysThrowTheSelectedItemTheWayThePlayerFaces()
        {
            yield return StartGame();
            var start = QuietRoom();
            var golem = R.AddMonster(MonsterKind.Golem, start + new Vec2i(2, 0));
            golem.SleepTurns = 100;
            R.Player.Inventory.Add(ItemKind.Bread);
            R.Player.Inventory.Add(ItemKind.Stone);
            R.Refresh();
            _keyboard.Hold(Key.LeftCtrl);
            yield return null;
            _keyboard.Hold(Key.LeftCtrl, Key.RightArrow);
            yield return null;
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(Key.I);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Inventory));
            Assert.That(IsShown("inventory"), Is.True);
            Assert.That(IconOf(Root.Q("bag").ElementAt(0)), Is.EqualTo(Stage.ItemSprite(ItemKind.Bread)), "持ち物に品の絵を出す");
            Assert.That(IconOf(Root.Q("bag").ElementAt(2)), Is.Null, "空の枠には絵を出さない");
            yield return _keyboard.Tap(Key.DownArrow);
            Assert.That(_game.Flow.Selected, Is.EqualTo(0), "2 列の格子で下の行がないので動かない");
            yield return _keyboard.Tap(Key.RightArrow);
            Assert.That(_game.Flow.Selected, Is.EqualTo(1), "右で隣へ");
            yield return _keyboard.Tap(Key.LeftArrow);
            Assert.That(_game.Flow.Selected, Is.EqualTo(0), "左で戻る");
            yield return _keyboard.Tap(Key.D);
            Assert.That(_game.Flow.Selected, Is.EqualTo(1));
            Assert.That(R.Player.Position, Is.EqualTo(start), "持ち物の画面の左右では歩かない");
            Assert.That(Text("detail-name"), Is.EqualTo("石"));
            Assert.That(IconOf(Root.Q("detail-icon")), Is.EqualTo(Stage.ItemSprite(ItemKind.Stone)), "説明にも選んだ品の絵");
            yield return _keyboard.Tap(Key.T);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing), "T は持ち物の画面では投げる（タイトルへは戻らない）");
            Assert.That(golem.Hp, Is.EqualTo(golem.MaxHp - R.Config.StoneDamage));
            Assert.That(R.Player.Inventory, Is.EqualTo(new[] { ItemKind.Bread }));
            Assert.That(Root.Q("lines").Children(), Has.Some.Matches<Label>(l => l.text.Contains("石が岩人形に当たった", StringComparison.Ordinal)));
        }

        private static Sprite IconOf(VisualElement element)
        {
            var e = element.ClassListContains("cell") ? element.Q(className: "cell-icon") : element;
            var image = e.style.backgroundImage;
            return image.keyword == StyleKeyword.Undefined ? image.value.sprite : null;
        }

        /// <summary>帯の間に映るワールドの範囲（行の数と、帯の間の中心）。</summary>
        private (float Rows, Vector3 Center) MapWindow()
        {
            var camera = _game.ViewCamera;
            var height = camera.orthographicSize * 2;
            var mapShare = (LanternGame.ReferenceHeight - LanternGame.TopBand - LanternGame.BottomBand) / LanternGame.ReferenceHeight;
            var bottomShare = LanternGame.BottomBand / LanternGame.ReferenceHeight;
            var bottom = camera.transform.position.y - (height / 2);
            var center = new Vector3(camera.transform.position.x, bottom + (height * bottomShare) + (height * mapShare / 2), 0);
            return (height * mapShare, Stage.transform.InverseTransformPoint(center));
        }

        [UnityTest]
        public IEnumerator CameraShowsTheWholeFloorOnTheTitleAndFollowsThePlayerInPlay()
        {
            yield return null;
            var (titleRows, _) = MapWindow();
            Assert.That(titleRows, Is.GreaterThanOrEqualTo(Stage.Height - .01f), "タイトルは盤の全体");
            yield return StartGame();
            var start = QuietRoom();
            yield return null;
            var (rows, center) = MapWindow();
            Assert.That(rows, Is.EqualTo(_game.Settings.VisibleRows).Within(.01f), "試合中は周りの数行だけ");
            Assert.That(rows, Is.LessThan(Stage.Height), "全体の俯瞰ではない");
            var expected = LanternStage.CellCenter(start, Stage.Height);
            Assert.That(center.x, Is.EqualTo(expected.x).Within(.01f));
            Assert.That(center.y, Is.EqualTo(expected.y).Within(.01f));
            yield return _keyboard.Tap(Key.Numpad6);
            yield return null;
            (_, center) = MapWindow();
            Assert.That(center.x, Is.EqualTo(expected.x + 1).Within(.01f), "自機について動く");
        }

        [UnityTest]
        public IEnumerator HoldingMShowsTheMinimapFromTheViewOnly()
        {
            yield return StartGame();
            var home = QuietRoom();
            Vec2i far = default;
            foreach (var room in R.Grid.Rooms)
            {
                if (!R.View.IsKnown(room.Center)) { far = room.Center; }
            }

            Assert.That(far, Is.Not.EqualTo(default(Vec2i)), "まだ見ていない部屋がある");
            var near = home + new Vec2i(1, 0);
            var seen = R.AddMonster(MonsterKind.Skitter, near);
            seen.SleepTurns = 1000;
            var hidden = R.AddMonster(MonsterKind.Golem, far);
            hidden.SleepTurns = 1000;
            R.Refresh();
            yield return null;
            Assert.That(IsShown("map-layer"), Is.False, "押していなければ出さない");

            var hash = R.Hash();
            _keyboard.Hold(Key.M);
            yield return null;
            yield return null;
            Assert.That(IsShown("map-layer"), Is.True, "押している間は出す");
            Assert.That(R.Hash(), Is.EqualTo(hash), "地図を見ても時間は進まない");
            var map = _game.Minimap;
            Assert.That(map.CenterOf(home), Is.EqualTo(LanternMinimap.Player));
            Assert.That(map.CenterOf(near), Is.EqualTo(LanternMinimap.Monster), "見えている敵は出す");
            Assert.That(map.CenterOf(far), Is.EqualTo(LanternMinimap.Empty), "見ていない所は地形も敵も出さない");
            Assert.That(map.CornerOf(home), Is.EqualTo(LanternMinimap.Room));

            _keyboard.Hold();
            yield return null;
            yield return null;
            Assert.That(IsShown("map-layer"), Is.False, "離すと消える");
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            yield return null;
            var startupTiles = Snapshot();
            var startupPlayer = PlayerLocal;
            yield return StartGame();

            // シードは実行ごとに変わるので、近くの敵に倒されて結果の画面へ移らないよう敵を除く。
            QuietRoom();
            for (int i = 0; i < 10; i++) { yield return _keyboard.Tap(Key.Space); }
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            yield return _keyboard.Tap(Key.T);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startupTiles));
            Assert.That(PlayerLocal, Is.EqualTo(startupPlayer));
            Assert.That(Stage.VisibleMonsters + Stage.VisibleItems + Stage.VisibleHits, Is.EqualTo(0));
            Assert.That(IsShown("stats"), Is.False);
        }

        private string Snapshot()
        {
            var sb = new System.Text.StringBuilder();
            for (int y = 0; y < Stage.Height; y++)
            {
                for (int x = 0; x < Stage.Width; x++)
                {
                    var cell = new Vector3Int(x, y, 0);
                    var tile = Stage.Terrain.GetTile(cell);
                    sb.Append(tile == null ? "." : tile.name).Append(Stage.Terrain.GetColor(cell).r.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                }
            }

            return sb.ToString();
        }

        [UnityTest]
        public IEnumerator DyingShowsTheResultAndEnterReturnsToTitle()
        {
            yield return StartGame();
            R.Player.Hp = 1;
            R.Player.Satiety = 0;
            yield return _keyboard.Tap(Key.Space);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Result));
            yield return null;
            Assert.That(Text("headline"), Is.EqualTo("力尽きた……"));
            Assert.That(Text("message"), Does.Contain("空腹"));
            Assert.That(_game.LastSound, Is.EqualTo("Died"));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [UnityTest]
        public IEnumerator AutopilotFinishesARunInTheRealSceneAndDrawingNeverLeaks()
        {
            yield return StartGame();
            _game.Flow.Pilot = new Autopilot(_game.Rules);
            var step = new System.Collections.Generic.List<double>();
            var draw = new System.Collections.Generic.List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            int maxMonsters = 0;
            int maxItems = 0;
            for (int i = 0; i < 20_000 && _game.Flow.Screen == AppScreen.Playing; i++)
            {
                watch.Restart();
                _game.Flow.StepPilot();
                watch.Stop();
                step.Add(watch.Elapsed.TotalMilliseconds);
                _game.ConsumeEvents();
                watch.Restart();
                _game.Render();
                watch.Stop();
                draw.Add(watch.Elapsed.TotalMilliseconds);
                maxMonsters = Math.Max(maxMonsters, Stage.VisibleMonsters);
                maxItems = Math.Max(maxItems, Stage.VisibleItems);
                if (i % 25 == 0) { AssertDrawingMatchesTheView(); }
                if (i % 200 == 0) { yield return null; }
            }

            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Result), "操縦役が決着まで進む");
            yield return null;
            AssertDrawingMatchesTheView();
            step.Sort();
            draw.Sort();
            double P(System.Collections.Generic.List<double> list, double q) => list[Math.Min(list.Count - 1, (int)(list.Count * q))];
            Debug.Log($"[Perf] 操作 {step.Count} 回：Submit p50 {P(step, .5):0.000} ms / p95 {P(step, .95):0.000} ms / 最大 {step[step.Count - 1]:0.000} ms、" +
                $"描画 p50 {P(draw, .5):0.000} ms / p95 {P(draw, .95):0.000} ms / 最大 {draw[draw.Count - 1]:0.000} ms、最多の敵 {maxMonsters}・品 {maxItems}、描画物 {Stage.PooledRenderers}");
            Assert.That(P(step, .95), Is.LessThan(5), "1 操作（敵の行動を含む）の p95");
            Assert.That(P(draw, .95), Is.LessThan(5), "描画の更新の p95");
        }

        /// <summary>描いている敵と品が、窓口の視界・記憶と一致する（視界外の敵を描かない）。</summary>
        private void AssertDrawingMatchesTheView()
        {
            var view = _game.Flow.View;
            int enabled = 0;
            foreach (var r in Stage.MonsterRenderers)
            {
                if (!r.enabled) { continue; }
                enabled++;
                var local = r.transform.localPosition;
                var p = new Vec2i(Mathf.FloorToInt(local.x), Stage.Height - 1 - Mathf.FloorToInt(local.y));
                Assert.That(view.IsVisible(p), Is.True, $"見えないマス {p} に敵を描いた");
                Assert.That(view.MonsterAt(p).HasValue, Is.True);
            }

            Assert.That(enabled, Is.EqualTo(view.Monsters.Count));
            foreach (var m in R.Monsters)
            {
                if (!R.IsVisible(m.Position)) { Assert.That(view.MonsterAt(m.Position), Is.Null); }
            }

            for (int y = 0; y < Stage.Height; y++)
            {
                for (int x = 0; x < Stage.Width; x++)
                {
                    var p = new Vec2i(x, y);
                    var tile = Stage.Terrain.GetTile(LanternStage.Cell(p, Stage.Height));
                    Assert.That(tile != null, Is.EqualTo(view.IsKnown(p)), $"既知でないマス {p} を描いた／既知のマスを描かない");
                }
            }
        }

        [UnityTest]
        public IEnumerator TitleBatchStopsAtInstructions([Values(2, 3, 4)] int count)
        {
            yield return null;
            var button = _game.HudRoot.Q<Button>("submit");
            for (int i = 0; i < count; i++) { SendButtonClick(button); }
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            yield return _keyboard.Tap(Key.NumpadEnter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator ClickAndKeyShareOneScreen([Values(false, true)] bool keyFirst)
        {
            yield return null;
            var button = _game.HudRoot.Q<Button>("submit");
            void Click()
            {
                InputSystem.onAfterUpdate -= Click;
                SendButtonClick(button);
            }

            if (keyFirst) { InputSystem.onAfterUpdate += Click; }
            else { Click(); }
            try
            {
                _keyboard.Hold(Key.Enter);
                yield return null;
            }
            finally { InputSystem.onAfterUpdate -= Click; }
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator TwoKeyboardDecisionsBeforeUpdate()
        {
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold();
            _keyboard.Hold(Key.NumpadEnter);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
        }

        private static void SendButtonClick(Button button)
        {
            PointerDown(button);
            PointerUp(button);
        }

        private static void PointerDown(Button button)
        {
            Assert.That(button, Is.Not.Null);
            var panelPoint = button.worldBound.center;
            using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, mousePosition = panelPoint, button = 0 }))
            {
                down.target = button;
                button.SendEvent(down);
            }
        }

        private static void PointerUp(Button button)
        {
            var panelPoint = button.worldBound.center;
            using (var up = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, mousePosition = panelPoint, button = 0 }))
            {
                up.target = button;
                button.SendEvent(up);
            }
        }

        [UnityTest]
        public IEnumerator OpeningInventoryCannotEatOrMoveInSameUpdate()
        {
            yield return StartGame();
            QuietRoom();
            R.Player.Inventory.Add(ItemKind.Bread);
            R.Player.Satiety = 10;
            R.Refresh();
            uint before = R.Hash();
            _keyboard.Hold(Key.I);
            _keyboard.Hold(Key.Enter);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Inventory));
            Assert.That(R.Hash(), Is.EqualTo(before));
            _keyboard.Hold(Key.I);
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            _game.Flow.Advance(LanternGame.Now + 2);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(R.Hash(), Is.EqualTo(before));
        }

        [UnityTest]
        public IEnumerator StartingCannotAlsoWait()
        {
            yield return _keyboard.Tap(Key.Enter);
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold(Key.Space);
            yield return null;
            _game.Flow.Advance(LanternGame.Now + 2);
            Assert.That(R.Player.Actions, Is.Zero);
        }

        [UnityTest]
        public IEnumerator PressOnTitleDoesNotStartFromInstructions()
        {
            yield return null;
            var button = _game.HudRoot.Q<Button>("submit");
            PointerDown(button);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            PointerUp(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            SendButtonClick(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator RestorationClickAndDelayedKeyCannotSubmit()
        {
            yield return null;
            var button = _game.HudRoot.Q<Button>("submit");
            _game.SendMessage("OnApplicationFocus", false);
            double lost = Time.realtimeSinceStartupAsDouble;
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            PointerDown(button);
            _keyboard.HoldAt(lost, Key.Enter);
            yield return null;
            _keyboard.Hold();
            yield return null;
            PointerUp(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
        }

        [UnityTest]
        public IEnumerator KeyBeforeFirstRenderOfInstructionsBelongsToTitle()
        {
            _game.Flow.Apply(Intent.Of(IntentKind.Submit, Time.realtimeSinceStartupAsDouble));
            _keyboard.Hold(Key.Enter);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.HowTo));
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }
    }
}
