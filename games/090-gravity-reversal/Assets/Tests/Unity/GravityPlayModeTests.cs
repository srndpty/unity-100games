using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using TileMotion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    /// <summary>実シーンを読み、仮想キーボード・マウスで遊ぶ。乱数を使わないので結果は実行ごとに同じ。</summary>
    public sealed class GravityPlayModeTests
    {
        private TestKeyboard _keyboard;
        private Mouse _mouse;
        private GravityGame _game;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _keyboard = new TestKeyboard();
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return SceneManager.LoadSceneAsync("Tiltroom", LoadSceneMode.Single);
            _game = UnityEngine.Object.FindAnyObjectByType<GravityGame>();
            Assert.That(_game, Is.Not.Null);
            yield return WaitUntil(() => _game.IsHudReady, 5f, "HUD がつながる");
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            _keyboard?.Dispose();
            _keyboard = null;
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); }
            _mouse = null;
        }

        private GravityFlow Flow => _game.Flow;

        private GravityRun Run => _game.Flow.Run;

        private Player Player => _game.Flow.Run.Player;

        private int TurnTicks => _game.Settings.Rules.TurnTicks;

        [UnityTest]
        public IEnumerator SolvingARoom_AndReturningToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Title));

            // 解答の再生は撮影と同じく Tick を直接進める（キーの経路は他のテストで確かめる）。
            _game.ExternalDriver = true;
            // 2 部屋目の解答は重力が上のまま終わる。
            Press(FlowKey.Confirm);
            Press(FlowKey.Down);
            Press(FlowKey.Confirm);
            Assert.That(Flow.Screen == FlowScreen.Play && Flow.RoomIndex == 1, Is.True);
            var pilot = new Pilot(Flow, _game.Settings.Load().Solutions.Routes[1]);
            while (pilot.SendNext(Flow.TimeOf(Flow.Tick + 1))) { _game.StepTick(); }
            pilot.Release(Flow.TimeOf(Flow.Tick + 1));
            _game.StepTick();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(Player.Gravity, Is.Not.EqualTo(Gravity.Down), "回したまま解き終える");
            for (var t = 0; t <= Flow.Settings.WinDelayTicks + 1; t++) { _game.StepTick(); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Cleared));
            Assert.That(_game.Hud.Menu.Items, Is.EqualTo(Texts.ResultItems.ToArray()));
            Assert.That(Camera.main.transform.eulerAngles.z, Is.Not.EqualTo(0f).Within(1f), "結果の画面でもカメラは回ったまま");

            Press(FlowKey.Down);
            Press(FlowKey.Down);
            Press(FlowKey.Confirm);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(_game.Hud.Menu.Items[1].Contains("✓", StringComparison.Ordinal), Is.True, "一覧にクリアの印が出る");
            Press(FlowKey.Back);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startup), "遊んだ後のタイトルの描画（カメラ・自機の向きを含む）が起動直後と同じ");
            Assert.That(_game.Hud.TopBarVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator HoldingRightMovesPlayer_AndReleasingStops()
        {
            yield return StartRoom(0);
            var x = Player.Body.X;
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => Player.Body.X > x + Units.Tile, 3f, "右へ 1 マス以上進む");
            _keyboard.Hold();
            yield return WaitUntil(() => Player.VelocityRight == 0, 2f, "離すと止まる");
            var stopped = Player.Body.X;
            yield return WaitSeconds(0.2f);
            Assert.That(Player.Body.X, Is.EqualTo(stopped));
        }

        /// <summary>
        /// 完了判定「重力の向きを変えても操作が一貫している」：4 つの重力それぞれで、回り終えたカメラでは重力が画面の下を向き、
        /// ← は画面の左・→ は画面の右へ動かす。カメラが回っている間（180 度・90 度とも）は ← も別の切り替えも効かず、自機は動かない
        /// （画面の向きと操作の向きが食い違う Tick がない）。キーは実際の入力の経路（仮想キーボード）で送る。
        /// </summary>
        [UnityTest]
        public IEnumerator CameraAndArrowKeysAgreeInAllFourGravities()
        {
            yield return StartRoom(0);
            yield return CheckScreenFrame(Gravity.Down);
            yield return MoveOnScreen(Key.RightArrow, +1);

            yield return TurnWith(Key.W, Gravity.Up);
            yield return CheckScreenFrame(Gravity.Up);
            yield return MoveOnScreen(Key.LeftArrow, -1);

            yield return TurnWith(Key.Q, Gravity.Right);
            yield return CheckScreenFrame(Gravity.Right);
            yield return MoveOnScreen(Key.LeftArrow, -1);

            yield return TurnWith(Key.UpArrow, Gravity.Left);
            yield return CheckScreenFrame(Gravity.Left);
            yield return MoveOnScreen(Key.RightArrow, +1);
            Assert.That(Run.Turns, Is.EqualTo(3));
            Assert.That(Run.Falls, Is.Zero);
        }

        /// <summary>
        /// 回転の途中の境界を、Tick を手で進めて決定的に確かめる（実時間のフレームに依らない）。180 度（下 → 上）と 90 度（上 → 右）で、
        /// 回転の Tick ごとに ← を押したまま別の切り替えを押しても自機は動かず、切り替えは断られ、カメラは Tick から決まる角度で
        /// 途切れずに回る。回り終えた次の Tick から、押したままの ← が画面の左へ効く。
        /// </summary>
        [UnityTest]
        public IEnumerator TurningTicksFreezeThePlayerAndTheCameraTurnsSmoothly()
        {
            yield return StartRoom(0);
            yield return WaitUntil(() => Player.Grounded && Player.VelocityRight == 0, 3f, "床に立つ");
            _game.ExternalDriver = true;
            yield return null;
            var camera = Camera.main;
            var maxStep = (180f * 1.5f / TurnTicks) + 0.5f;
            foreach (var (key, expected) in new[] { (FlowKey.Up, Gravity.Up), (FlowKey.TurnLeft, Gravity.Right) })
            {
                var from = Player.Gravity;
                Send(key, true);
                Send(key, false);
                _game.StepTick();
                Assert.That(Player.Gravity, Is.EqualTo(expected), $"{key} で {expected} へ");
                var body = Player.Body;
                var previous = camera.transform.eulerAngles.z;
                Assert.That(Mathf.DeltaAngle(previous, GravityFrame.CameraDegrees(from)), Is.EqualTo(0f).Within(0.01f), "切り替えた Tick のカメラは前の向き");

                Send(FlowKey.Left, true);
                for (var t = 1; t <= TurnTicks; t++)
                {
                    Send(FlowKey.TurnRight, true);
                    Send(FlowKey.TurnRight, false);
                    _game.StepTick();
                    var at = $"{from} → {expected} の回転の {t} Tick 目";
                    Assert.That(Player.Body, Is.EqualTo(body), $"{at}：← を押しても動かない");
                    Assert.That((Player.Gravity, Player.PreviousGravity), Is.EqualTo((expected, from)), $"{at}：切り替えは断る");
                    Assert.That(Flow.Refusal, Is.EqualTo(TurnOutcome.Turning));
                    var z = camera.transform.eulerAngles.z;
                    Assert.That(Mathf.DeltaAngle(z, GravityCamera.Degrees(from, expected, t, TurnTicks)), Is.EqualTo(0f).Within(0.01f), $"{at}：カメラは Tick から決まる角度");
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(z, previous)), Is.LessThanOrEqualTo(maxStep), $"{at}：カメラが飛ばない");
                    AssertBoardBetweenBars(camera, _game.Stage.BoardRoot, Run.Room.Size, at);
                    previous = z;
                }

                Assert.That(Mathf.DeltaAngle(previous, GravityFrame.CameraDegrees(expected)), Is.EqualTo(0f).Within(0.01f), "回り終えた");
                var start = camera.WorldToScreenPoint(_game.Stage.PlayerRenderer.transform.position);
                for (var t = 0; t < 4; t++) { _game.StepTick(); }
                var moved = camera.WorldToScreenPoint(_game.Stage.PlayerRenderer.transform.position) - start;
                Assert.That(moved.x, Is.LessThan(-1f), $"回り終えた後は ← で画面の左へ（{moved}）");

                Send(FlowKey.Left, false);
                for (var t = 0; t < 400 && !(Player.Grounded && Player.VelocityRight == 0 && Player.SinceTurn >= TurnTicks); t++) { _game.StepTick(); }
                Assert.That(Player.Grounded, Is.True, $"{expected} の面に立つ");
                Assert.That(Run.Status, Is.EqualTo(RunStatus.Playing));
            }

            yield return null;
        }

        /// <summary>Tick を手で進めるテスト用：次の Tick の時刻に Flow へキーを送る。</summary>
        private void Send(FlowKey key, bool down) => Flow.Key(Flow.TimeOf(Flow.Tick + 1), key, down);

        [UnityTest]
        public IEnumerator FallingShowsFallenAndRespawnsAtTheStart()
        {
            yield return StartRoom(0);
            _keyboard.Hold(Key.D);
            yield return WaitUntil(() => Run.Status == RunStatus.Fallen, 5f, "トゲに触れて倒れる");
            _keyboard.Hold();
            yield return null;
            Assert.That(_game.Hud.NoticeText, Is.EqualTo(Texts.Fallen));
            Assert.That(_game.Stage.PlayerRenderer.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.PlayerFallen)));
            yield return _keyboard.Tap(Key.Space);
            yield return WaitUntil(() => Run.Status == RunStatus.Playing, 3f, "少しして戻る");
            yield return null;
            Assert.That(Player.Body, Is.EqualTo(Run.Room.StartBox), "部屋の始めに戻る");
            Assert.That(Run.Falls, Is.EqualTo(1));
            Assert.That(_game.Stage.PlayerRenderer.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.Player)));
        }

        [UnityTest]
        public IEnumerator LockedFloorRefusesTheTurn_AndShowsTheReasonForAWhile()
        {
            yield return StartRoom(3);
            yield return WaitUntil(() => Player.Grounded, 2f, "灰色の床に立つ");
            yield return _keyboard.Tap(Key.W);
            yield return WaitUntil(() => Flow.RefusalShown, 2f, "断られる");
            yield return null;
            Assert.That(Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(Run.Turns, Is.Zero);
            Assert.That(_game.Hud.NoticeText, Is.EqualTo(Texts.Refusal(TurnOutcome.Locked)));
            Assert.That(_game.CameraDegrees, Is.EqualTo(0f), "カメラは回らない");
            yield return WaitUntil(() => !Flow.RefusalShown, 3f, "知らせが消える");
            yield return null;
            Assert.That(_game.Hud.NoticeText, Is.EqualTo(Run.Room.Hint));
        }

        [UnityTest]
        public IEnumerator RestartKeyStartsOverWithTheStartGravity()
        {
            yield return StartRoom(1);
            yield return WaitUntil(() => Player.Grounded, 2f, "床に立つ");
            yield return _keyboard.Tap(Key.E);
            yield return WaitUntil(() => Player.Gravity == Gravity.Right, 2f, "右へ切り替わる");
            yield return _keyboard.Tap(Key.R);
            yield return WaitUntil(() => Run.Restarts == 1, 2f, "R でやり直す");
            yield return null;
            Assert.That(Player.Gravity, Is.EqualTo(Run.Room.StartGravity));
            Assert.That(_game.CameraDegrees, Is.EqualTo(0f), "やり直すとカメラはすぐ始めの向き");
        }

        [UnityTest]
        public IEnumerator PauseAndFocusLossStopTheRoom()
        {
            yield return StartRoom(2);
            yield return WaitUntil(() => Run.Ticks > 10, 2f, "進む");
            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Paused, 2f, "一時停止");
            var ticks = Run.Ticks;
            var hash = Run.Hash();
            yield return WaitSeconds(0.3f);
            Assert.That(Run.Hash(), Is.EqualTo(hash), "一時停止の間は進まない");
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo("一時停止"));

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play, 2f, "続ける");
            yield return WaitUntil(() => Run.Ticks > ticks, 2f, "再開すると進む");

            _game.SendMessage("OnApplicationFocus", false);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスを失うと一時停止");
            hash = Run.Hash();
            yield return WaitSeconds(0.3f);
            Assert.That(Run.Hash(), Is.EqualTo(hash));
            _game.SendMessage("OnApplicationFocus", true);
            yield return WaitSeconds(0.2f);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "復帰しても手で再開するまで止まったまま");
        }

        [UnityTest]
        public IEnumerator SelectingAnotherRoomRedrawsStageAndHud()
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (var i = 1; i < Flow.RoomCount; i++)
            {
                yield return _keyboard.Tap(Key.DownArrow);
                yield return WaitUntil(() => Flow.Cursor == i, 2f, $"{i + 1} 部屋目を選ぶ");
                yield return null;
                Assert.That(_game.Stage.ShownRoom, Is.EqualTo(i), "後ろの描画が選んだ部屋になる");
                Assert.That(_game.Hud.OverlayBody, Is.EqualTo(Flow.Rooms.Rooms[i].Hint));
            }

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.RoomIndex == 4, 2f, "5 部屋目を始める");
            yield return null;
            Assert.That(_game.Hud.HeadingText, Is.EqualTo(Texts.Heading(Flow.Rooms.Rooms[4])));
            Assert.That(_game.Hud.OverlayVisible, Is.False);
            Assert.That(_game.Stage.ShownRoom, Is.EqualTo(4));
        }

        [UnityTest]
        public IEnumerator ClickingMenuItemsWorksLikeKeys()
        {
            yield return ClickItem(1);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.HowTo, 2f, "遊び方のボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Title, 2f, "タイトルへ戻るボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "部屋をえらぶボタン");
            yield return ClickItem(2);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.RoomIndex == 2, 2f, "3 部屋目の項目");
        }

        [UnityTest]
        public IEnumerator ClickRightAfterRegainingFocusIsIgnored()
        {
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            yield return ClickItem(0);
            yield return WaitSeconds(0.3f);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "ウィンドウを選び直すクリックはボタンを押さない");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "その後のクリックは効く");
        }

        /// <summary>
        /// どの部屋も、回転の途中のどの角度でも、上下の HUD の帯に掛からず画面に収まる（カメラの大きさは <see cref="GravityGame.CameraSize"/>）。
        /// 盤の中心は原点（カメラの回転の中心）。
        /// </summary>
        [UnityTest]
        public IEnumerator EveryRoomFitsBetweenTheBarsAtEveryAngle()
        {
            yield return null;
            Assert.That(_game.Stage.StructureProblems(), Is.Empty);
            var camera = Camera.main;
            foreach (var room in Flow.Rooms.Rooms)
            {
                GravityGame.ShowStart(_game.Stage, room);
                var root = _game.Stage.BoardRoot;
                var low = root.TransformPoint(Vector3.zero);
                var high = root.TransformPoint(new Vector3(room.Size, room.Size, 0f));
                Assert.That(low.x, Is.EqualTo(-high.x).Within(0.001f), $"{room.Name}: 中心が原点（カメラの回転の中心）");
                Assert.That(low.y, Is.EqualTo(-high.y).Within(0.001f));
                for (var degrees = 0; degrees < 360; degrees += 3)
                {
                    camera.transform.rotation = Quaternion.Euler(0f, 0f, degrees);
                    camera.orthographicSize = GravityGame.CameraSize(camera.aspect, degrees);
                    AssertBoardBetweenBars(camera, root, room.Size, $"{room.Name} の {degrees} 度");
                }

                Assert.That(GravityGame.CameraSize(camera.aspect, 90f), Is.EqualTo(GravityGame.OrthographicSize(camera.aspect)).Within(0.0001f), "軸に沿った向きでは引かない");
            }
        }

        /// <summary>盤の 4 隅が画面の中で、上下の HUD の帯の間にある。</summary>
        private static void AssertBoardBetweenBars(Camera camera, Transform root, int size, string at)
        {
            var bottom = (float)GravityHud.BottomBarHeight / GravityHud.ReferenceHeight;
            var top = 1f - ((float)GravityHud.TopBarHeight / GravityHud.ReferenceHeight);
            foreach (var corner in new[] { Vector3.zero, new Vector3(size, 0f, 0f), new Vector3(0f, size, 0f), new Vector3(size, size, 0f) })
            {
                var v = camera.WorldToViewportPoint(root.TransformPoint(corner));
                Assert.That(v.y, Is.InRange(bottom - 0.001f, top + 0.001f), $"{at}: 隅 {corner} の縦 {v.y}");
                Assert.That(v.x, Is.InRange(-0.001f, 1.001f), $"{at}: 隅 {corner} の横 {v.x}");
            }
        }

        /// <summary>
        /// 切り替えのキーを押し、回っている間（カメラが新しい向きに着くまで）は ← を押したままでも、見えたフレームでは自機が動かず
        /// 重力もカメラの回転の始めも変わらないことを確かめる（実時間なので、どの Tick が見えるかはフレームしだい。
        /// 回転の途中の Tick ごとの境界は <see cref="TurningTicksFreezeThePlayerAndTheCameraTurnsSmoothly"/> で Tick を手で進めて確かめる）。回っている途中の角度を経て回り終え、接地して止まるまで待つ。
        /// </summary>
        private IEnumerator TurnWith(Key key, Gravity expected)
        {
            var before = _game.CameraDegrees;
            var from = Player.Gravity;
            yield return _keyboard.Tap(key);
            yield return WaitUntil(() => Player.Gravity == expected, 2f, $"{key} で {expected} へ切り替わる");
            var turned = Player.Body;
            var sawMiddle = false;
            var end = Time.realtimeSinceStartupAsDouble + 3f;
            _keyboard.Hold(Key.LeftArrow);
            while (Player.SinceTurn < TurnTicks)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(end), "時間内に回り終えない");
                Assert.That(Player.Body, Is.EqualTo(turned), $"{from} → {expected}：回っている間は ← を押しても動かない（{Player.SinceTurn} Tick 目）");
                Assert.That((Player.Gravity, Player.PreviousGravity), Is.EqualTo((expected, from)), "回っている間の切り替えは断る（カメラの回転の始めも変わらない）");
                var d = _game.CameraDegrees;
                if (Mathf.Abs(Mathf.DeltaAngle(d, before)) > 1f && Mathf.Abs(Mathf.DeltaAngle(d, GravityFrame.CameraDegrees(expected))) > 1f) { sawMiddle = true; }
                yield return null;
            }

            _keyboard.Hold();
            yield return WaitUntil(() => Player.Grounded && Player.VelocityRight == 0, 5f, $"{expected} の面に立って止まる");
            yield return null;

            // 実時間で進むので、回っている途中の Tick を描いたフレームがなければ Tick から角度を求めて確かめる。
            if (!sawMiddle)
            {
                var d = GravityCamera.Degrees(Player.PreviousGravity, Player.Gravity, TurnTicks / 2, TurnTicks);
                sawMiddle = Mathf.Abs(Mathf.DeltaAngle(d, before)) > 1f;
            }

            Assert.That(sawMiddle, Is.True, "回っている途中の角度がある");
        }

        /// <summary>カメラの角度が重力の表どおりで、重力の向き（世界）が画面の真下に写る。</summary>
        private IEnumerator CheckScreenFrame(Gravity gravity)
        {
            yield return WaitUntil(() => Player.Grounded && Player.SinceTurn >= TurnTicks, 3f, "立って止まる");
            yield return null;
            var camera = Camera.main;
            Assert.That(Mathf.DeltaAngle(camera.transform.eulerAngles.z, GravityFrame.CameraDegrees(gravity)), Is.EqualTo(0f).Within(0.01f));
            var (gx, gy) = GravityFrame.Down(gravity);
            var o = camera.WorldToScreenPoint(Vector3.zero);
            var d = camera.WorldToScreenPoint(new Vector3(gx, gy, 0f)) - o;
            Assert.That(d.y, Is.LessThan(-1f), $"{gravity}: 重力が画面の下 {d}");
            Assert.That(Mathf.Abs(d.x), Is.LessThan(0.01f * Mathf.Abs(d.y)), $"{gravity}: 真下 {d}");
            Assert.That(Mathf.DeltaAngle(_game.Stage.PlayerRenderer.transform.eulerAngles.z, GravityFrame.CameraDegrees(gravity)), Is.EqualTo(0f).Within(0.01f), "自機の頭が画面の上");
        }

        /// <summary>キーを押して、自機の絵が画面の <paramref name="direction"/>（+1 右・-1 左）へ動き、上下にはほとんど動かないことを確かめる。</summary>
        private IEnumerator MoveOnScreen(Key key, int direction)
        {
            var camera = Camera.main;
            var start = camera.WorldToScreenPoint(_game.Stage.PlayerRenderer.transform.position);
            var body = Player.Body;
            _keyboard.Hold(key);
            yield return WaitUntil(() => Math.Abs(Player.Body.X - body.X) + Math.Abs(Player.Body.Y - body.Y) >= Units.Tile / 2, 3f, $"{key} で動く");
            _keyboard.Hold();
            yield return WaitUntil(() => Player.VelocityRight == 0, 2f, "離すと止まる");
            yield return null;
            var end = camera.WorldToScreenPoint(_game.Stage.PlayerRenderer.transform.position);
            var moved = end - start;
            Assert.That(moved.x * direction, Is.GreaterThan(5f), $"{key} で画面の{(direction > 0 ? "右" : "左")}へ動く（{moved}、重力 {Player.Gravity}）");
            Assert.That(Mathf.Abs(moved.y), Is.LessThan(0.5f), $"上下には動かない（{moved}）");
        }

        private void Press(FlowKey key)
        {
            Playability.Press(Flow, key);
            _game.Draw();
        }

        private IEnumerator StartRoom(int room)
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (var i = 0; i < room; i++) { yield return _keyboard.Tap(Key.DownArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.RoomIndex == room, 2f, $"{room + 1} 部屋目");
        }

        /// <summary>画面を走査して HUD の項目の上の点を探し、左ボタンを押して離す。</summary>
        private IEnumerator ClickItem(int item)
        {
            yield return null;
            Vector2? found = null;
            for (var y = 4; y < Screen.height && found == null; y += 6)
            {
                for (var x = 4; x < Screen.width; x += 6)
                {
                    var p = new Vector2(x, y);
                    if (_game.Hud.HitTest(p) == item)
                    {
                        found = p;
                        break;
                    }
                }
            }

            Assert.That(found.HasValue, Is.True, $"項目 {item} が画面にない");
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = found.Value }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = found.Value });
            yield return null;
        }

        private List<string> Snapshot()
        {
            var stage = _game.Stage;
            var all = stage.Tiles.Append(stage.PlayerRenderer);
            var list = all.Where(r => r.enabled)
                .Select(r => $"{r.sprite.name}@{r.transform.localPosition.x:F3},{r.transform.localPosition.y:F3}r{r.transform.localEulerAngles.z:F1}{r.flipX}")
                .OrderBy(s => s, StringComparer.Ordinal).ToList();
            list.Add($"camera r{Camera.main.transform.eulerAngles.z:F2}");
            return list;
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds, string what)
        {
            var end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartupAsDouble > end) { Assert.Fail("時間内に届かない: " + what); }
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            var end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { yield return null; }
        }
    }
}
