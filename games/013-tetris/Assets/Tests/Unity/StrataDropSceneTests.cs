using System.Collections;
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
    public sealed class StrataDropSceneTests
    {
        private const float WaitLimitSeconds = 5f;

        // 長押しの開始遅延（10 Tick）より長く待つ。
        private const float ReleaseSettleSeconds = .3f;
        private const int MaxPieces = 400;

        private TestKeyboard _keyboard;
        private System.Action _afterUpdate;
        private System.Action<object, InputActionChange> _trace;
        private StrataDropGame _game;

        [UnitySetUp]
        public IEnumerator Load()
        {
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("StrataDrop");
            yield return null;
            _game = Object.FindAnyObjectByType<StrataDropGame>();
            for (var i = 0; i < 30 && _game.HudRoot == null; i++) { yield return null; }
            Assert.That(_game.HudRoot, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator Unload()
        {
            // コルーチン中断時は using や finally が完了しない場合もある。
            using (_keyboard)
            {
                try { StopAfterUpdate(); }
                finally { StopTrace(); }
            }

            yield return null;
        }

        private void StopAfterUpdate()
        {
            if (_afterUpdate == null) { return; }
            InputSystem.onAfterUpdate -= _afterUpdate;
            _afterUpdate = null;
        }

        private void StopTrace()
        {
            if (_trace == null) { return; }
            InputSystem.onActionChange -= _trace;
            _trace = null;
        }

        private StrataFlow Flow => _game.Flow;

        private StrataGame Game => _game.Flow.Game;

        private ActivePiece Active => Game.Active.Value;

        private string Text(string name) => _game.HudRoot.Q<Label>(name).text;

        private bool IsShown(string name) => _game.HudRoot.Q(name).style.display.value == DisplayStyle.Flex;

        private IEnumerator Begin()
        {
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        private void LoseGame()
        {
            for (var i = 0; i < MaxPieces && Flow.Screen == AppScreen.Playing; i++)
            {
                while (Flow.Screen == AppScreen.Playing && Game.Phase == GamePhase.Clearing) { Flow.StepTick(); }
                Flow.Perform(GameCommand.HardDrop);
            }

            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        private void PlayUntilClearing()
        {
            for (var i = 0; i < MaxPieces && Game.Phase != GamePhase.Clearing; i++)
            {
                foreach (var command in Autopilot.PlanPiece(Game)) { Flow.Perform(command); }
            }

            Assert.That(Game.Phase, Is.EqualTo(GamePhase.Clearing));
        }

        private void SetFocus(bool focus) => _game.SendMessage("OnApplicationFocus", focus);

        private void AssertViewMatchesGame()
        {
            _game.Render();
            var view = _game.View;
            var locked = 0;
            for (var y = 0; y < StrataDropView.DrawnRows; y++)
            {
                for (var x = 0; x < Board.Width; x++)
                {
                    var kind = Game.Board.At(x, y);
                    if (kind.HasValue) { locked++; }
                    var expected = kind.HasValue ? view.OreSprite(kind.Value) : null;
                    Assert.That(view.LockedSpriteAt(x, y), Is.SameAs(expected), $"({x}, {y})");
                }
            }

            Assert.That(view.ShownLockedCells, Is.EqualTo(locked));
            if (Game.Active is not ActivePiece piece) { return; }
            for (var i = 0; i < PieceShapes.CellCount; i++)
            {
                var cell = piece.CellAt(i);
                var distance = (view.ActiveCellPosition(i) - view.CellPosition(cell.X, cell.Y)).magnitude;
                Assert.That(distance, Is.LessThan(.001f), $"{i} 番目のマス");
            }
        }

        [Test]
        public void SettingsAssetIsValid()
        {
            Assert.DoesNotThrow(_game.Settings.Validate);
        }

        [UnityTest]
        public IEnumerator Title_ShowsNameAndControls()
        {
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(Text("headline"), Is.EqualTo("STRATA DROP"));
            Assert.That(Text("message"), Does.Contain("Space"));
            Assert.That(Text("message"), Does.Contain("ホールド"));
            Assert.That(IsShown("overlay"), Is.True);
            Assert.That(IsShown("quit"), Is.True);
            Assert.That(_game.View.ShownActiveCells, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Enter_StartsTheGameAndHidesTheOverlay()
        {
            yield return Begin();
            yield return null;
            Assert.That(IsShown("overlay"), Is.False);
            Assert.That(IsShown("stats"), Is.True);
            Assert.That(_game.View.ShownActiveCells, Is.EqualTo(PieceShapes.CellCount));
            Assert.That(_game.View.ShownGhostCells, Is.EqualTo(PieceShapes.CellCount));
            Assert.That(_game.View.ShownNextCells, Is.EqualTo(StrataGame.PreviewCount * PieceShapes.CellCount));
        }

        [UnityTest]
        public IEnumerator ArrowKeys_MoveThePiece()
        {
            yield return Begin();
            var startX = Active.X;
            yield return _keyboard.Tap(Key.LeftArrow);
            Assert.That(Active.X, Is.EqualTo(startX - 1));
            yield return _keyboard.Tap(Key.D);
            Assert.That(Active.X, Is.EqualTo(startX));
            AssertViewMatchesGame();
        }

        [UnityTest]
        public IEnumerator HeldKey_RepeatsAndStopsWhenReleased()
        {
            yield return Begin();

            // 離した後も壁まで余裕があるよう、右へ寄せてから左へ長押しする。
            yield return _keyboard.Tap(Key.RightArrow);
            yield return _keyboard.Tap(Key.RightArrow);
            var startX = Active.X;

            _keyboard.Hold(Key.LeftArrow);
            var deadline = Time.realtimeSinceStartup + WaitLimitSeconds;
            while (Active.X > startX - 2 && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.That(Active.X, Is.LessThanOrEqualTo(startX - 2));

            _keyboard.Hold();
            yield return null;
            yield return null;
            var releasedX = Active.X;
            var settle = Time.realtimeSinceStartup + ReleaseSettleSeconds;
            while (Time.realtimeSinceStartup < settle) { yield return null; }
            Assert.That(Active.X, Is.EqualTo(releasedX));
        }

        [UnityTest]
        public IEnumerator RotateKeys_TurnThePieceBothWays()
        {
            yield return Begin();
            if (Active.Kind == PieceKind.O) { Flow.Perform(GameCommand.HardDrop); }
            var start = Active.Rotation;

            yield return _keyboard.Tap(Key.UpArrow);
            Assert.That(Active.Rotation, Is.EqualTo(PieceShapes.Turn(start, true)));
            yield return _keyboard.Tap(Key.Z);
            Assert.That(Active.Rotation, Is.EqualTo(start));
            yield return _keyboard.Tap(Key.X);
            Assert.That(Active.Rotation, Is.EqualTo(PieceShapes.Turn(start, true)));
        }

        [UnityTest]
        public IEnumerator Space_LocksThePieceAndShowsIt()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Space);
            Assert.That(_game.View.ShownLockedCells, Is.EqualTo(PieceShapes.CellCount));
            AssertViewMatchesGame();
        }

        [UnityTest]
        public IEnumerator C_HoldsThePieceOnce()
        {
            yield return Begin();
            var kind = Active.Kind;
            yield return _keyboard.Tap(Key.C);
            Assert.That(Game.HoldKind, Is.EqualTo(kind));
            Assert.That(_game.View.ShownHoldCells, Is.EqualTo(PieceShapes.CellCount));

            var next = Active.Kind;
            yield return _keyboard.Tap(Key.C);
            Assert.That(Active.Kind, Is.EqualTo(next));
        }

        [UnityTest]
        public IEnumerator Time_MakesThePieceFall()
        {
            yield return Begin();
            var startY = Active.Y;
            var deadline = Time.realtimeSinceStartup + WaitLimitSeconds;
            while (Active.Y == startY && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.That(Active.Y, Is.LessThan(startY));
        }

        [UnityTest]
        public IEnumerator Clearing_FlashesTheRowsThenRemovesThem()
        {
            yield return Begin();
            PlayUntilClearing();
            var rows = Game.ClearingRows.Count;
            _game.Render();
            Assert.That(_game.View.ShownFlashes, Is.EqualTo(rows));

            var deadline = Time.realtimeSinceStartup + WaitLimitSeconds;
            while (Game.Phase == GamePhase.Clearing && Time.realtimeSinceStartup < deadline) { yield return null; }
            yield return null;
            Assert.That(_game.View.ShownFlashes, Is.EqualTo(0));
            AssertViewMatchesGame();
        }

        [UnityTest]
        public IEnumerator Escape_PausesAndEnterResumes()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Paused));
            Assert.That(Text("headline"), Is.EqualTo("一時停止"));
            Assert.That(IsShown("restart"), Is.True);

            var ticks = Game.TickCount;
            yield return null;
            yield return null;
            Assert.That(Game.TickCount, Is.EqualTo(ticks));

            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator PauseScreen_RestartsAndReturnsToTitle()
        {
            yield return Begin();
            var seed = Flow.GameSeed;
            yield return _keyboard.Tap(Key.P);
            yield return _keyboard.Tap(Key.R);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(Flow.GameSeed, Is.Not.EqualTo(seed));

            yield return _keyboard.Tap(Key.P);
            yield return _keyboard.Tap(Key.T);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Title));
            yield return null;
            Assert.That(_game.View.ShownLockedCells, Is.EqualTo(0));
            Assert.That(_game.View.ShownNextCells, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator FullCycle_StartLoseResultAndReplay()
        {
            yield return Begin();
            var seed = Flow.GameSeed;
            LoseGame();
            yield return null;
            Assert.That(Text("headline"), Is.EqualTo("採掘終了"));
            Assert.That(Text("message"), Does.Contain("スコア"));
            Assert.That(IsShown("overlay"), Is.True);

            yield return _keyboard.Tap(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Result));

            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(Flow.GameSeed, Is.Not.EqualTo(seed));
            Assert.That(Game.Board, Is.EqualTo(Board.Empty));
            Assert.That(IsShown("overlay"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLoss_PausesAndStaysPausedAfterReturning()
        {
            yield return Begin();
            SetFocus(false);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Paused));

            SetFocus(true);
            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [UnityTest]
        public IEnumerator FocusLoss_DropsAPauseKeyPressedInTheSameFrame()
        {
            yield return Begin();
            _keyboard.Hold(Key.Escape);
            yield return null;
            SetFocus(false);
            _keyboard.Hold();
            yield return null;
            SetFocus(true);
            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [UnityTest]
        public IEnumerator FocusReturn_IgnoresTheClickThatSelectedTheWindow()
        {
            var quits = 0;
            _game.QuitHandler = () => quits++;
            yield return null;
            yield return null;
            var quit = _game.HudRoot.Q<Button>("quit");

            SetFocus(false);
            yield return null;
            SetFocus(true);
            PointerEvents.Click(quit);
            yield return null;
            yield return null;
            Assert.That(quits, Is.EqualTo(0));

            PointerEvents.Click(quit);
            yield return null;
            yield return null;
            Assert.That(quits, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator QuitButton_IsHiddenOutsideOfTheTitle()
        {
            yield return Begin();
            yield return null;
            Assert.That(IsShown("quit"), Is.False);

            Flow.TogglePause();
            yield return null;
            Assert.That(IsShown("quit"), Is.False);
        }

        [UnityTest]
        public IEnumerator Buttons_FollowTheSameRulesAsTheKeys()
        {
            yield return null;
            yield return null;
            PointerEvents.Click(_game.HudRoot.Q<Button>("submit"));
            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));

            Flow.TogglePause();
            yield return null;
            yield return null;
            yield return null;
            PointerEvents.Click(_game.HudRoot.Q<Button>("title"));
            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [UnityTest]
        public IEnumerator View_FollowsALongerGame()
        {
            yield return Begin();
            for (var i = 0; i < 30 && Flow.Screen == AppScreen.Playing; i++)
            {
                while (Game.Phase == GamePhase.Clearing) { Flow.StepTick(); }
                foreach (var command in Autopilot.PlanPiece(Game)) { Flow.Perform(command); }
                AssertViewMatchesGame();
                yield return null;
            }
        }

        private static IEnumerator WaitForInput(double seconds)
        {
            var end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { yield return null; }
        }

        [UnityTest]
        public IEnumerator AlternateAfterPause([Values(false, true)] bool releaseFirst)
        {
            yield return _keyboard.Tap(Key.Enter);
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            _keyboard.Hold(Key.RightArrow, Key.Escape);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            _keyboard.Hold(Key.RightArrow, Key.Escape);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
            _keyboard.Hold(Key.RightArrow);
            yield return WaitForInput(.4);
            if (releaseFirst) { _keyboard.Hold(); }
            yield return null;
            var start = Active.X;
            if (releaseFirst) { _keyboard.Hold(Key.D); }
            else { _keyboard.Hold(Key.RightArrow, Key.D); }
            yield return WaitForInput(.4);
            Assert.That(Active.X, Is.GreaterThan(start));
        }

        [UnityTest]
        public IEnumerator PhysicalCallbacks()
        {
            yield return _keyboard.Tap(Key.Enter);
            const string arrow = "Right0";
            const string d = "Right1";
            var actual = new System.Collections.Generic.List<(string, InputActionChange)>();
            void Trace(object source, InputActionChange change)
            {
                if (source is InputAction a && a.name.StartsWith("Right", System.StringComparison.Ordinal) &&
                    change is InputActionChange.ActionStarted or InputActionChange.ActionPerformed or InputActionChange.ActionCanceled)
                {
                    actual.Add((a.name, change));
                }
            }

            var previous = System.Array.Empty<Key>();
            IEnumerator Hold(params Key[] keys)
            {
                _keyboard.Hold(keys);
                yield return null;
                var expected = new System.Collections.Generic.List<(string, InputActionChange)>();
                foreach (var (key, name) in new[] { (Key.RightArrow, arrow), (Key.D, d) })
                {
                    var wasDown = System.Array.IndexOf(previous, key) >= 0;
                    var down = System.Array.IndexOf(keys, key) >= 0;
                    if (down == wasDown) { continue; }
                    if (down)
                    {
                        expected.Add((name, InputActionChange.ActionStarted));
                        expected.Add((name, InputActionChange.ActionPerformed));
                    }
                    else { expected.Add((name, InputActionChange.ActionCanceled)); }
                }

                Assert.That(actual, Is.EqualTo(expected));
                actual.Clear();
                previous = keys;
            }

            _trace = Trace;
            InputSystem.onActionChange += _trace;
            try
            {
                // 先押しと後押しを順に解放し、次は停止中に追加。最後はリセットで両方を離す。
                foreach (var keys in new[]
                {
                    new[] { Key.RightArrow }, new[] { Key.RightArrow, Key.D }, new[] { Key.D }, System.Array.Empty<Key>(),
                    new[] { Key.RightArrow }, new[] { Key.RightArrow, Key.D }, new[] { Key.RightArrow }, System.Array.Empty<Key>(),
                    new[] { Key.RightArrow }, new[] { Key.RightArrow, Key.Escape }, new[] { Key.RightArrow, Key.D },
                    new[] { Key.RightArrow, Key.D, Key.Escape }, new[] { Key.D }, System.Array.Empty<Key>(),
                })
                {
                    yield return Hold(keys);
                }

                yield return Hold(Key.RightArrow);
                _game.SendMessage("OnApplicationFocus", false);
                yield return Hold(Key.RightArrow, Key.D);
                InputSystem.ResetDevice(Keyboard.current);
                // リセットで同時に離れた 2 キーの通知順は問わない。
                Assert.That(actual, Is.EquivalentTo(new[]
                {
                    (arrow, InputActionChange.ActionCanceled), (d, InputActionChange.ActionCanceled),
                }));
                actual.Clear();
                previous = System.Array.Empty<Key>();
                _game.SendMessage("OnApplicationFocus", true);
                yield return Hold(Key.D);
                yield return Hold();
                Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            }
            finally { StopTrace(); }
        }

        [UnityTest]
        public IEnumerator OnlyFreshKeysAfterFocus()
        {
            yield return _keyboard.Tap(Key.Enter);
            var before = Time.realtimeSinceStartupAsDouble;
            _game.SendMessage("OnApplicationFocus", false);
            var during = Time.realtimeSinceStartupAsDouble;
            _game.SendMessage("OnApplicationFocus", true);
            _keyboard.HoldAt(before, Key.Escape);
            yield return null;
            _keyboard.HoldAt(during, Key.Enter);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
            var start = Active.X;
            _keyboard.Hold(Key.D);
            yield return WaitForInput(.1);
            Assert.That(Active.X, Is.GreaterThan(start));
        }

        [UnityTest]
        public IEnumerator DuplicateFocusKeepsQueuedEdge([Values(false, true)] bool release)
        {
            yield return _keyboard.Tap(Key.Enter);
            var start = Active.X;
            if (release)
            {
                _keyboard.Hold(Key.D);
                yield return null;
            }

            var notified = false;
            void AfterInput()
            {
                if (notified || Keyboard.current.dKey.isPressed == release) { return; }
                notified = true;
                _game.SendMessage("OnApplicationFocus", true);
            }

            // InputAction が列に積んだ後、ゲームの Update より前に同じ通知を送る。
            _afterUpdate = AfterInput;
            InputSystem.onAfterUpdate += _afterUpdate;
            try
            {
                if (release) { _keyboard.Hold(); }
                else { _keyboard.Hold(Key.D); }
                yield return null;
            }
            finally { StopAfterUpdate(); }

            Assert.That(notified, Is.True);
            if (release)
            {
                for (var i = 0; i < 12; i++) { Flow.StepTick(); }
            }

            Assert.That(Active.X, Is.EqualTo(start + 1));
        }

        // 入力を同期配送し、ゲームの Update 前に両方が製品の列に入ったことも確認する。
        private void QueueTap(Key key)
        {
            _keyboard.Hold(key);
            _keyboard.Hold();
            InputSystem.Update();
        }

        private int PendingCount()
        {
            var field = _game.GetType().GetField("_intents", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return ((ICollection)field.GetValue(_game)).Count;
        }

        private Button HudButton(string name) => _game.HudRoot.Q<Button>(name);

        [UnityTest]
        public IEnumerator PauseBatch([Values(2, 3, 4)] int count)
        {
            yield return Begin();
            for (int i = 0; i < count; i++) { QueueTap(i == 0 ? Key.Escape : Key.Enter); }
            Assert.That(PendingCount(), Is.EqualTo(count));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator EscapeTwiceStaysPaused()
        {
            yield return Begin();
            QueueTap(Key.Escape);
            QueueTap(Key.Escape);
            Assert.That(PendingCount(), Is.EqualTo(2));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [UnityTest]
        public IEnumerator MenuClickAndEnter([Values("title", "submit", "restart", "start")] string name)
        {
            if (name != "start")
            {
                yield return Begin();
                yield return _keyboard.Tap(Key.Escape);
            }

            yield return null;
            PointerEvents.Click(HudButton(name == "start" ? "submit" : name));
            QueueTap(Key.Enter);
            Assert.That(PendingCount(), Is.EqualTo(2));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(name == "title" ? AppScreen.Title : AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator PressOnPauseCannotStartAtTitle()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Escape);
            var button = HudButton("submit");
            PointerEvents.Down(button);
            yield return _keyboard.Tap(Key.T);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            PointerEvents.Up(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            PointerEvents.Click(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator TitleClickThenRightDoesNotMove()
        {
            yield return null;
            PointerEvents.Click(HudButton("submit"));
            _keyboard.Hold(Key.RightArrow);
            InputSystem.Update();
            Assert.That(PendingCount(), Is.EqualTo(2));
            yield return null;
            var flow = _game.Flow;
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(Active.X, Is.EqualTo(new StrataGame(_game.Settings.Rules, flow.GameSeed).Active.Value.X));
        }

        [UnityTest]
        public IEnumerator ReturnClickHeldAcrossFrames()
        {
            yield return null;
            var button = HudButton("submit");
            _game.SendMessage("OnApplicationFocus", false);
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold();
            InputSystem.Update();
            Assert.That(PendingCount(), Is.Zero);
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            PointerEvents.Down(button);
            yield return null;
            yield return null;
            yield return null;
            PointerEvents.Up(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator DropNeedsANewPress([Values(false, true)] bool resume)
        {
            if (resume)
            {
                yield return Begin();
                yield return _keyboard.Tap(Key.Escape);
            }

            QueueTap(Key.Enter);
            QueueTap(Key.Space);
            Assert.That(PendingCount(), Is.GreaterThanOrEqualTo(2));
            yield return null;
            Assert.That(_game.View.ShownLockedCells, Is.Zero);
            yield return _keyboard.Tap(Key.Space);
            Assert.That(_game.View.ShownLockedCells, Is.EqualTo(PieceShapes.CellCount));
        }

        [UnityTest]
        public IEnumerator LosingDropCannotReplay()
        {
            yield return Begin();
            var reference = new StrataGame(_game.Settings.Rules, Flow.GameSeed);
            int count = 0;
            while (reference.Phase == GamePhase.Falling && count++ < MaxPieces)
            {
                reference.Apply(GameCommand.HardDrop);
            }

            Assert.That(reference.Phase, Is.EqualTo(GamePhase.GameOver));
            for (int i = 1; i < count; i++) { Flow.Perform(GameCommand.HardDrop); }
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
            QueueTap(Key.Space);
            QueueTap(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [UnityTest]
        public IEnumerator TwoClicksCannotRestartFromTitle()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Escape);
            PointerEvents.Click(HudButton("title"));
            PointerEvents.Click(HudButton("submit"));
            Assert.That(PendingCount(), Is.EqualTo(2));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [UnityTest]
        public IEnumerator DecisionBeforeResultRender()
        {
            var flow = _game.Flow;
            yield return Begin();
            LoseGame();
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            QueueTap(Key.Enter);
            yield return null;
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [UnityTest]
        public IEnumerator TitleKeyThenClickCannotStart()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Escape);
            QueueTap(Key.T);
            PointerEvents.Click(HudButton("submit"));
            Assert.That(PendingCount(), Is.EqualTo(2));
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [UnityTest]
        public IEnumerator OldSubmitAfterRoundTrip()
        {
            yield return Begin();
            yield return _keyboard.Tap(Key.Escape);
            var button = HudButton("submit");
            PointerEvents.Down(button);
            yield return _keyboard.Tap(Key.T);
            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
            PointerEvents.Up(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [UnityTest]
        public IEnumerator PressBeforeFocusLossCannotSubmitAfterReturn()
        {
            yield return null;
            var button = HudButton("submit");
            PointerEvents.Down(button);
            _game.SendMessage("OnApplicationFocus", false);
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            yield return null;
            yield return null;
            yield return null;
            PointerEvents.Up(button);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [UnityTest]
        public IEnumerator ResumeAndRotationNeedSeparateUpdates([Values(Key.Z, Key.X)] Key key)
        {
            yield return Begin();
            if (Active.Kind == PieceKind.O) { Flow.Perform(GameCommand.HardDrop); }
            yield return _keyboard.Tap(Key.Escape);
            var start = Active.Rotation;
            PointerEvents.Click(HudButton("submit"));
            QueueTap(key);
            Assert.That(PendingCount(), Is.GreaterThanOrEqualTo(2));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(Active.Rotation, Is.EqualTo(start));
            yield return _keyboard.Tap(key);
            Assert.That(Active.Rotation, Is.EqualTo(PieceShapes.Turn(start, key == Key.X)));
        }
    }
}
