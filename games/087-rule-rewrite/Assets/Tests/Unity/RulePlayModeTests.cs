using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    /// <summary>実シーンを読み、仮想キーボードで遊ぶ。乱数を使わないので結果は実行ごとに同じ。</summary>
    public sealed class RulePlayModeTests
    {
        private TestKeyboard _keyboard;
        private Mouse _mouse;
        private RuleGame _game;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _keyboard = new TestKeyboard();
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return SceneManager.LoadSceneAsync("Rulewright", LoadSceneMode.Single);
            _game = UnityEngine.Object.FindAnyObjectByType<RuleGame>();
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

        [UnityTest]
        public IEnumerator KeysSolveALevel_AndReturningToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Title));

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (int i = 0; i < 4; i++) { yield return _keyboard.Tap(Key.RightArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == 4, 2f, "5 問目");

            foreach (char c in AppLabSolution(4)) { yield return _keyboard.Tap(KeyOf(c)); }
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Result, 5f, "結果の画面");
            Assert.That(Flow.IsCleared(4), Is.True);
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Won));
            Assert.That(_game.Hud.Menu.Items, Is.EqualTo(Texts.ResultItems.ToArray()));

            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧へ戻る");
            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Title, 2f, "タイトルへ戻る");
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startup), "遊んだ後のタイトルの盤が起動直後と同じ");
        }

        [UnityTest]
        public IEnumerator ClickingButtonsAndCardsWorksLikeKeys()
        {
            yield return ClickItem(1);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.HowTo, 2f, "遊び方のボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Title, 2f, "タイトルへ戻るボタン");
            yield return ClickItem(0);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "問題をえらぶボタン");
            yield return ClickItem(4);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == 4, 2f, "5 問目の札");

            yield return ClickItem(-1, anywhere: true);
            yield return WaitSeconds(0.2f);
            Assert.That(Flow.Puzzle.Moves, Is.EqualTo(0), "遊ぶ画面のクリックは何もしない");

            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Paused, 2f, "一時停止");
            yield return ClickItem(2);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一時停止の「問題の一覧へ」");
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
        public IEnumerator InputWhileFocusIsLostIsIgnored()
        {
            yield return StartLevel(0);
            int x = BotX();
            _game.SendMessage("OnApplicationFocus", false);
            yield return _keyboard.Tap(Key.RightArrow);
            _keyboard.Hold(Key.RightArrow);
            yield return WaitSeconds(0.6f);
            Assert.That(BotX(), Is.EqualTo(x), "フォーカスを失っている間に押したキーは動かさず、繰り返しもしない");
            yield return _keyboard.Tap(Key.Escape);
            yield return WaitSeconds(0.1f);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play), "Esc も効かない");

            _game.SendMessage("OnApplicationFocus", true);
            yield return WaitSeconds(0.3f);
            Assert.That(BotX(), Is.EqualTo(x), "失っている間から押したままのキーは、復帰しても動かさない");
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(Key.RightArrow);
            yield return WaitUntil(() => BotX() == x + 1, 2f, "復帰した後に押し直したキーは効く");

            // 失っている間に起きて、復帰した後に届いた押下（イベントの時刻が復帰より前）も効かない。
            _game.SendMessage("OnApplicationFocus", false);
            double lostAt = Time.realtimeSinceStartupAsDouble;
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            var keyboard = Keyboard.current;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow), lostAt);
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return WaitSeconds(0.3f);
            Assert.That(BotX(), Is.EqualTo(x + 1), "復帰より前の時刻の押下は捨てる");
        }

        [UnityTest]
        public IEnumerator HoldingMoveRepeats_AndStopsOnRelease()
        {
            yield return StartLevel(0);
            int x0 = BotX();
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => BotX() >= x0 + 3, 3f, "押し続けると繰り返す");
            _keyboard.Hold();
            yield return null;
            int stopped = BotX();
            yield return WaitSeconds(0.5f);
            Assert.That(BotX(), Is.EqualTo(stopped), "離したら止まる");

            _keyboard.Hold(Key.Z);
            yield return WaitUntil(() => BotX() == x0, 3f, "Z を押し続けると戻り続ける");
            _keyboard.Hold();
            yield return WaitSeconds(0.3f);
            Assert.That(Flow.Puzzle.HistoryCount, Is.EqualTo(0), "全て戻した");
        }

        [UnityTest]
        public IEnumerator TwoKeysForOneMove_ReleasingOneKeepsRepeating()
        {
            yield return StartLevel(0);
            int x0 = BotX();
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            _keyboard.Hold(Key.RightArrow, Key.D);
            yield return null;
            _keyboard.Hold(Key.D);
            yield return WaitUntil(() => BotX() >= x0 + 3, 3f, "→ を離しても D を押している間は繰り返す");
            _keyboard.Hold();
            yield return null;
        }

        [UnityTest]
        public IEnumerator OtherKeyOfTheSameMoveWorksWhileAStaleKeyIsHeld()
        {
            // → を押したまま Esc で一時停止し、Enter で再開してから D を押す（PR のレビューの手順）。
            yield return StartLevel(0);
            int x0 = BotX();
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => BotX() == x0 + 1, 2f, "→ の 1 手");
            _keyboard.Hold(Key.RightArrow, Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Paused, 2f, "一時停止");
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            _keyboard.Hold(Key.RightArrow, Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play, 2f, "続ける");
            _keyboard.Hold(Key.RightArrow);
            int x1 = BotX();
            yield return WaitSeconds(0.5f);
            Assert.That(BotX(), Is.EqualTo(x1), "一時停止の前から押したままの → は再開しても繰り返さない");

            _keyboard.Hold(Key.RightArrow, Key.D);
            yield return WaitUntil(() => BotX() == x1 + 1, 2f, "→ を押したままでも D は効く");
            _keyboard.Hold(Key.D);
            yield return WaitUntil(() => BotX() >= x1 + 3, 3f, "→ を離しても D の長押しは続く");
            _keyboard.Hold();
            yield return null;
            int stopped = BotX();
            yield return WaitSeconds(0.5f);
            Assert.That(BotX(), Is.EqualTo(stopped), "両方離すと止まる");
        }

        [UnityTest]
        public IEnumerator RuleChangeUpdatesHudAndTextBrightness()
        {
            yield return StartLevel(0);
            _game.ExternalDriver = true;
            var goal = TextPiece("GOAL");
            Assert.That(_game.Hud.RuleLines, Has.No.Member("STAR IS GOAL"));
            Assert.That(ColorOf(goal), Is.EqualTo(RuleStageView.InactiveText), "成り立たない文字は暗い");

            string moves = AppLabSolution(0);
            for (int i = 0; i < moves.Length && !HasRule("STAR", "GOAL"); i++)
            {
                Playability.Press(Flow, KeyFlow(moves[i]));
                Settle();
            }

            yield return null;
            Assert.That(HasRule("STAR", "GOAL"), Is.True);
            Assert.That(_game.Hud.RuleLines, Has.Member("STAR IS GOAL"));
            Assert.That(ColorOf(goal), Is.EqualTo(Color.white), "成り立った文字は明るい");

            Playability.Press(Flow, FlowKey.Undo);
            Settle();
            yield return null;
            Assert.That(_game.Hud.RuleLines, Has.No.Member("STAR IS GOAL"), "戻すと一覧からも消える");
            Assert.That(ColorOf(goal), Is.EqualTo(RuleStageView.InactiveText));
        }

        [UnityTest]
        public IEnumerator StuckShowsNotice_AndUndoClearsIt()
        {
            yield return StartLevel(3);
            foreach (char c in "RRRRRR") { yield return _keyboard.Tap(KeyOf(c)); }
            yield return WaitUntil(() => Flow.Puzzle.Status == PuzzleStatus.Stuck, 2f, "溶けて行き詰まる");
            yield return null;
            Assert.That(_game.Hud.BannerText, Is.EqualTo(Texts.Stuck));
            yield return _keyboard.Tap(Key.Z);
            yield return WaitUntil(() => Flow.Puzzle.Status == PuzzleStatus.Playing, 2f, "戻すと遊べる");
            yield return null;
            Assert.That(_game.Hud.BannerText, Is.Empty);
        }

        [UnityTest]
        public IEnumerator PauseAndFocusLossStopMoves()
        {
            yield return StartLevel(0);
            yield return _keyboard.Tap(Key.Escape);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Paused, 2f, "一時停止");
            int x = BotX();
            yield return _keyboard.Tap(Key.RightArrow);
            yield return WaitUntil(() => Flow.Cursor == 1, 2f, "一時停止のメニューを動かす");
            yield return null;
            Assert.That(BotX(), Is.EqualTo(x));
            Assert.That(_game.Hud.Menu.Selected, Is.EqualTo(1));
            yield return _keyboard.Tap(Key.UpArrow);
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play, 2f, "続ける");

            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => BotX() == x + 1, 2f, "押した 1 手");
            _game.SendMessage("OnApplicationFocus", false);
            yield return WaitSeconds(0.6f);
            Assert.That(BotX(), Is.EqualTo(x + 1), "フォーカスを失ったら押している状態を捨てる");
            _keyboard.Hold();
            yield return null;
        }

        [UnityTest]
        public IEnumerator SelectingAnotherLevelRedrawsBoardAndHud()
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            var first = Snapshot();
            yield return _keyboard.Tap(Key.RightArrow);
            yield return WaitUntil(() => Flow.Cursor == 1, 2f, "2 問目を選ぶ");
            yield return null;
            var second = Snapshot();
            Assert.That(second, Is.Not.EqualTo(first), "一覧のカーソルの問題を描く");
            Assert.That(_game.Stage.ShownCount, Is.EqualTo(Flow.Levels.Levels[1].Start.Pieces.Count));

            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play, 2f, "2 問目");
            yield return null;
            Assert.That(_game.Hud.LevelText, Is.EqualTo(Texts.LevelLabel(Flow.Levels.Levels[1])));
            Assert.That(Snapshot(), Is.EqualTo(second), "始めた盤は一覧で描いた盤と同じ");
        }

        [UnityTest]
        public IEnumerator StagePrefabHasEverySpriteAndPieceSlot()
        {
            yield return null;
            Assert.That(_game.Stage.MissingSprites(Flow.Words), Is.Empty);
            foreach (var level in Flow.Levels.Levels)
            {
                RuleGame.ShowStart(_game.Stage, level, Flow.Words);
                Assert.That(_game.Stage.ShownCount, Is.EqualTo(level.Start.Pieces.Count), level.Name);
                foreach (var r in _game.Stage.PieceRenderers.Where(r => r.enabled))
                {
                    Assert.That(r.sprite, Is.Not.Null, level.Name);
                    var local = r.transform.localPosition;
                    var size = RuleStageView.CellSize(level.Start);
                    var world = _game.Stage.BoardRoot.position + (local * size);
                    Assert.That(RuleStageView.BoardArea.Contains(world), Is.True, $"{level.Name}: 盤の範囲に収まる {world}");
                }
            }
        }

        private RuleFlow Flow => _game.Flow;

        /// <summary>画面を走査して HUD の項目の上の点を探し、左ボタンを押して離す（<paramref name="anywhere"/> なら項目の外）。</summary>
        private IEnumerator ClickItem(int item, bool anywhere = false)
        {
            yield return null;
            Vector2? found = null;
            for (int y = 4; y < Screen.height && found == null; y += 6)
            {
                for (int x = 4; x < Screen.width; x += 6)
                {
                    var p = new Vector2(x, y);
                    if (anywhere ? _game.Hud.HitTest(p) < 0 : _game.Hud.HitTest(p) == item)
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

        // 撮影と同じく、滑る演出を Tick で終えてから補間なしで描く。
        private void Settle()
        {
            for (int t = 0; t <= Flow.Settings.SlideTicks; t++) { _game.StepTick(); }
        }

        private static string AppLabSolution(int index)
        {
            var settings = UnityEngine.Object.FindAnyObjectByType<RuleGame>().Settings;
            return settings.Load().Solutions.Moves[index];
        }

        private IEnumerator StartLevel(int level)
        {
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 2f, "一覧");
            for (int i = 0; i < level; i++) { yield return _keyboard.Tap(Key.RightArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Play && Flow.LevelIndex == level, 2f, $"{level + 1} 問目");
        }

        private int BotX() => Flow.Puzzle.Board.Pieces.First(p => !p.Glyph.IsText && Flow.Words.NounName(p.Glyph.Noun) == "BOT").X;

        private bool HasRule(string s, string c) =>
            Flow.Words.TryFind(s, out var sw) && Flow.Words.TryFind(c, out var cw) && Flow.Puzzle.Rules.Has(sw.Index, cw);

        private Piece TextPiece(string name) =>
            Flow.Puzzle.Board.Pieces.First(p => p.Glyph.IsText && Flow.Words.NameOf(p.Glyph.Word) == name);

        /// <summary>その駒を描いている置き場の色（位置で探す）。</summary>
        private Color ColorOf(Piece start)
        {
            Assert.That(Flow.Puzzle.Board.TryGet(start.Id, out var piece), Is.True);
            var at = _game.Stage.CellWorld(Flow.Puzzle.Board, piece.X, piece.Y);
            var sprite = _game.Stage.SpriteOf(piece.Glyph, Flow.Words);
            var r = _game.Stage.PieceRenderers.First(x => x.enabled && x.sprite == sprite && (x.transform.position - at).sqrMagnitude < 1e-4f);
            return r.color;
        }

        private List<string> Snapshot() =>
            _game.Stage.PieceRenderers.Where(r => r.enabled)
                .Select(r => $"{r.sprite.name}@{r.transform.localPosition.x:F3},{r.transform.localPosition.y:F3}#{r.color}")
                .OrderBy(s => s, StringComparer.Ordinal).ToList();

        private static Key KeyOf(char c) => c switch
        {
            'U' => Key.UpArrow,
            'D' => Key.DownArrow,
            'L' => Key.LeftArrow,
            _ => Key.RightArrow,
        };

        private static FlowKey KeyFlow(char c) => c switch
        {
            'U' => FlowKey.Up,
            'D' => FlowKey.Down,
            'L' => FlowKey.Left,
            _ => FlowKey.Right,
        };

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds, string what)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartupAsDouble > end) { Assert.Fail("時間内に届かない: " + what); }
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { yield return null; }
        }
    }
}
