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
    public sealed class RewindPlayModeTests
    {
        private TestKeyboard _keyboard;
        private Mouse _mouse;
        private RewindGame _game;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _keyboard = new TestKeyboard();
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return SceneManager.LoadSceneAsync("Backtick", LoadSceneMode.Single);
            _game = UnityEngine.Object.FindAnyObjectByType<RewindGame>();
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

        private RewindFlow Flow => _game.Flow;

        private RewindRun Run => _game.Flow.Run;

        [UnityTest]
        public IEnumerator SolvingALevel_AndReturningToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Title));

            // 解答の再生は撮影と同じく Tick を直接進める（キーの経路は他のテストで確かめる）。
            _game.ExternalDriver = true;
            Press(FlowKey.Confirm);
            Press(FlowKey.Confirm);
            Assert.That(Flow.Screen == FlowScreen.Play && Flow.LevelIndex == 0, Is.True);
            var pilot = new Pilot(Flow, _game.Settings.Load().Solutions.Routes[0]);
            while (pilot.SendNext(Flow.TimeOf(Flow.Tick + 1))) { _game.StepTick(); }
            pilot.Release(Flow.TimeOf(Flow.Tick + 1));
            _game.StepTick();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            for (var t = 0; t <= Flow.Settings.WinDelayTicks + 1; t++) { _game.StepTick(); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Flow.Audit().Ok, Is.True);
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Cleared));
            Assert.That(_game.Hud.Menu.Items, Is.EqualTo(Texts.ResultItems.ToArray()));

            Press(FlowKey.Back);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(_game.Hud.Menu.Items[0].Contains("✓", StringComparison.Ordinal), Is.True, "一覧にクリアの印が出る");
            Press(FlowKey.Back);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startup), "遊んだ後のタイトルの描画が起動直後と同じ");
            Assert.That(_game.Hud.TopBarVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator HoldingRightMovesPlayer_AndReleasingStops()
        {
            yield return StartLevel(0);
            var x = Run.Player.Body.X;
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => Run.Player.Body.X > x + Units.Tile, 3f, "右へ 1 マス以上進む");
            _keyboard.Hold();
            yield return WaitUntil(() => Run.Player.VelocityX == 0, 2f, "離すと止まる");
            var stopped = Run.Player.Body.X;
            yield return WaitSeconds(0.2f);
            Assert.That(Run.Player.Body.X, Is.EqualTo(stopped));
            Assert.That(Run.WorldTick, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator ShiftRewindsOnlyWhileHeld_AndTintsOnlyTimedObjects()
        {
            yield return StartLevel(0);
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => Run.WorldTick >= 40, 3f, "40 Tick 進む");
            _keyboard.Hold();
            yield return null;
            var before = Run.WorldTick;

            _keyboard.Hold(Key.LeftShift);
            yield return WaitUntil(() => Run.WorldTick <= before - 10, 3f, "押している間は世界の時刻が戻る");
            Assert.That(Flow.Rewinding, Is.True);
            yield return null;
            Assert.That(_game.Stage.ShownRewinding, Is.True);
            Assert.That(_game.Stage.PlayerRenderer.color, Is.EqualTo(RewindPalette.RewindTint), "自機は巻き戻しの色");
            var goal = GoalRenderer();
            Assert.That(goal.color, Is.EqualTo(Color.white), "ゴール（緑の物）は色を保つ");
            Assert.That(_game.Hud.RewindText, Is.Not.Empty);
            Assert.That(Run.ImmuneTick, Is.GreaterThan(Run.WorldTick), "免疫の時刻は進み続ける");

            _keyboard.Hold();
            yield return WaitUntil(() => !Flow.Rewinding, 2f, "離すと止まる");
            var released = Run.WorldTick;
            yield return WaitSeconds(0.2f);
            Assert.That(Run.WorldTick, Is.GreaterThanOrEqualTo(released), "離した後は戻らない");
            Assert.That(_game.Stage.PlayerRenderer.color, Is.EqualTo(Color.white));
            Assert.That(_game.Hud.RewindText, Is.Empty);
        }

        [UnityTest]
        public IEnumerator FallingStopsTime_AndShiftResumes()
        {
            yield return StartLevel(3);
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => Run.Status == RunStatus.Fallen, 5f, "敵に触れて倒れる");
            _keyboard.Hold();
            yield return null;
            var fallenAt = Run.WorldTick;
            var immune = Run.ImmuneTick;
            yield return WaitSeconds(0.3f);
            Assert.That(Run.WorldTick, Is.EqualTo(fallenAt), "倒れている間は世界の時刻が止まる");
            Assert.That(Run.ImmuneTick, Is.EqualTo(immune), "免疫の時刻も止まる");
            Assert.That(_game.Hud.NoticeText, Is.EqualTo(Texts.Fallen));
            Assert.That(_game.Stage.PlayerRenderer.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.PlayerFallen)));

            yield return _keyboard.Tap(Key.Space);
            yield return WaitSeconds(0.2f);
            Assert.That(Run.Status, Is.EqualTo(RunStatus.Fallen), "倒れている間のジャンプは効かない");

            _keyboard.Hold(Key.RightShift);
            yield return WaitUntil(() => Run.Status == RunStatus.Playing && Run.WorldTick < fallenAt - 20, 3f, "巻き戻すと再開できる");
            _keyboard.Hold();
            yield return null;
            Assert.That(_game.Stage.PlayerRenderer.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.Player)));
        }

        [UnityTest]
        public IEnumerator RestartFromFallenStartsOver()
        {
            yield return StartLevel(3);
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => Run.Status == RunStatus.Fallen, 5f, "倒れる");
            _keyboard.Hold();
            yield return _keyboard.Tap(Key.R);
            yield return WaitUntil(() => Run.Status == RunStatus.Playing && Run.Restarts == 1, 2f, "R でやり直す");
            Assert.That(Run.WorldTick, Is.LessThan(30));
        }

        [UnityTest]
        public IEnumerator GreenSwitchStaysPressedWhileRewinding()
        {
            yield return StartLevel(0);
            _game.ExternalDriver = true;
            var pilot = new Pilot(Flow, _game.Settings.Load().Solutions.Routes[0]);
            while (!Run.Immune.IsPressed(0) && pilot.SendNext(Flow.TimeOf(Flow.Tick + 1))) { _game.StepTick(); }
            Assert.That(Run.Immune.IsPressed(0), Is.True);
            var green = GreenRenderer();
            Assert.That(green.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.GreenSwitchOn)));

            for (var i = 0; i < 40; i++)
            {
                pilot.SendNext(Flow.TimeOf(Flow.Tick + 1));
                _game.StepTick();
            }

            Assert.That(Flow.Rewinding, Is.True);
            Assert.That(green.sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.GreenSwitchOn)), "巻き戻しても押されたまま");
            Assert.That(green.color, Is.EqualTo(Color.white), "緑のスイッチには巻き戻しの色を掛けない");
            Assert.That(_game.Stage.PlayerRenderer.color, Is.EqualTo(RewindPalette.RewindTint));
            Assert.That(GoalRenderer().sprite, Is.EqualTo(_game.Stage.SpriteOf(Art.GoalOpen)));
            yield return null;
        }

        [UnityTest]
        public IEnumerator PauseAndFocusLossStopBothClocks()
        {
            yield return StartLevel(2);
            yield return WaitUntil(() => Run.WorldTick > 10, 2f, "進む");
            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Paused, 2f, "一時停止");
            var world = Run.WorldTick;
            var immune = Run.ImmuneTick;
            yield return WaitSeconds(0.3f);
            Assert.That((Run.WorldTick, Run.ImmuneTick), Is.EqualTo((world, immune)), "一時停止の間は 2 つの時計とも止まる");
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo("一時停止"));

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play, 2f, "続ける");
            yield return WaitUntil(() => Run.WorldTick > world, 2f, "再開すると進む");

            _game.SendMessage("OnApplicationFocus", false);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスを失うと一時停止");
            world = Run.WorldTick;
            immune = Run.ImmuneTick;
            yield return WaitSeconds(0.3f);
            Assert.That((Run.WorldTick, Run.ImmuneTick), Is.EqualTo((world, immune)));
            _game.SendMessage("OnApplicationFocus", true);
            yield return WaitSeconds(0.2f);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "復帰しても手で再開するまで止まったまま");
        }

        [UnityTest]
        public IEnumerator SelectingAnotherLevelRedrawsStageAndHud()
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (var i = 1; i < Flow.LevelCount; i++)
            {
                yield return _keyboard.Tap(Key.DownArrow);
                yield return WaitUntil(() => Flow.Cursor == i, 2f, $"{i + 1} 問目を選ぶ");
                yield return null;
                Assert.That(_game.Stage.ShownWidth, Is.EqualTo(Flow.Levels.Levels[i].Width), "後ろの描画が選んだ問題になる");
                Assert.That(_game.Hud.OverlayBody, Is.EqualTo(Flow.Levels.Levels[i].Hint));
            }

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == 4, 2f, "5 問目を始める");
            yield return null;
            Assert.That(_game.Hud.HeadingText, Is.EqualTo(Texts.Heading(Flow.Levels.Levels[4])));
            Assert.That(_game.Hud.OverlayVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator ClickingMenuItemsWorksLikeKeys()
        {
            yield return ClickItem(1);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.HowTo, 2f, "遊び方のボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Title, 2f, "タイトルへ戻るボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "問題をえらぶボタン");
            yield return ClickItem(2);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == 2, 2f, "3 問目の項目");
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

        [UnityTest]
        public IEnumerator EveryLevelFitsTheBoardArea()
        {
            yield return null;
            Assert.That(_game.Stage.StructureProblems(), Is.Empty);
            foreach (var level in Flow.Levels.Levels)
            {
                RewindGame.ShowStart(_game.Stage, level);
                var root = _game.Stage.BoardRoot;
                var low = root.TransformPoint(Vector3.zero);
                var high = root.TransformPoint(new Vector3(level.Width, level.Height, 0f));
                Assert.That(RewindStageView.BoardArea.Contains(low + new Vector3(0.001f, 0.001f, 0f)), Is.True, $"{level.Name}: 左下 {low}");
                Assert.That(RewindStageView.BoardArea.Contains(high - new Vector3(0.001f, 0.001f, 0f)), Is.True, $"{level.Name}: 右上 {high}");
                var camera = Camera.main;
                var view = camera.orthographicSize;
                Assert.That(RewindStageView.BoardArea.yMax, Is.LessThanOrEqualTo(view));
                Assert.That(RewindStageView.BoardArea.xMax, Is.LessThanOrEqualTo(view * camera.aspect + 0.001f));
            }
        }

        private void Press(FlowKey key)
        {
            Playability.Press(Flow, key);
            _game.Draw();
        }

        private SpriteRenderer GoalRenderer() => TileOf(TileKind.Goal);

        private SpriteRenderer GreenRenderer() => TileOf(TileKind.GreenSwitch);

        private SpriteRenderer TileOf(TileKind kind)
        {
            var level = Run.Level;
            for (var row = 0; row < level.Height; row++)
            {
                for (var column = 0; column < level.Width; column++)
                {
                    if (level.TileAt(column, row) == kind) { return _game.Stage.TileRenderer(level, column, row); }
                }
            }

            throw new InvalidOperationException(kind + " がない");
        }

        private IEnumerator StartLevel(int level)
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (var i = 0; i < level; i++) { yield return _keyboard.Tap(Key.DownArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == level, 2f, $"{level + 1} 問目");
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
            var all = stage.Tiles.Concat(stage.Platforms).Concat(stage.Walkers).Append(stage.PlayerRenderer);
            return all.Where(r => r.enabled)
                .Select(r => $"{r.sprite.name}@{r.transform.localPosition.x:F3},{r.transform.localPosition.y:F3}#{r.color}{r.flipX}")
                .OrderBy(s => s, StringComparer.Ordinal).ToList();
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
