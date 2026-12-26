using System;
using System.Collections.Generic;
using Game.Core;
using Games100.Input;

namespace Game.App
{
    public enum AppScreen
    {
        Title,
        LevelSelect,
        Playing,
        Cleared,
    }

    public enum IntentKind
    {
        Press,
        Release,
        Undo,
        Restart,
        Submit,
        Back,
        Select,
        Quit,
    }

    [Flags]
    public enum FlowEvents
    {
        None = 0,
        Moved = 1 << 0,
        Pushed = 1 << 1,
        BoxPlaced = 1 << 2,
        Undone = 1 << 3,
        Restarted = 1 << 4,
        Cleared = 1 << 5,
        CursorMoved = 1 << 6,
        QuitRequested = 1 << 7,
    }

    /// <summary>画面遷移と、プレイヤーの操作を Core へ渡す窓口。</summary>
    public sealed class HarborFlow
    {
        /// <summary>面選択の1行あたりの面数。</summary>
        public const int SelectColumns = 5;

        private readonly IReadOnlyList<LevelMap> _levels;
        private readonly MoveRepeater _repeater;
        private readonly ActionBindings[] _keys = new ActionBindings[(int)Direction.Right + 1];
        private readonly List<(int Version, IntentKind Kind, Direction Direction, int Key, int Level)> _pending = new();
        private bool _hasFocus = true;
        private FlowEvents _events;

        public HarborFlow(IReadOnlyList<LevelMap> levels, float repeatDelay, float repeatInterval)
        {
            _levels = levels ?? throw new ArgumentNullException(nameof(levels));
            if (levels.Count == 0) { throw new ArgumentException("面がありません。", nameof(levels)); }
            _repeater = new MoveRepeater(repeatDelay, repeatInterval);
            Records = new SessionRecords(levels.Count);
        }

        public AppScreen Screen { get; private set; }
        public int ScreenVersion { get; private set; }
        public SokobanGame? Game { get; private set; }
        public SessionRecords Records { get; }

        /// <summary>面選択のカーソル。プレイ中は遊んでいる面の番号（0 始まり）。</summary>
        public int SelectedLevel { get; private set; }

        public int LevelCount => _levels.Count;
        public bool HasNextLevel => SelectedLevel + 1 < _levels.Count;

        /// <summary>キーとボタンを受信時の画面に結び付け、次の Tick で順に適用する。</summary>
        public void Enqueue(IntentKind kind, Direction direction = default, int key = 0, int level = 0)
        {
            if (_hasFocus) { _pending.Add((ScreenVersion, kind, direction, key, level)); }
        }

        /// <summary>今の画面での決定。タイトル→面選択→プレイ、クリア後は次の面（最終問なら面選択）へ進む。</summary>
        public void Submit()
        {
            if (!_hasFocus) { return; }
            switch (Screen)
            {
                case AppScreen.Title:
                    Show(AppScreen.LevelSelect);
                    break;
                case AppScreen.LevelSelect:
                    Begin(SelectedLevel);
                    break;
                case AppScreen.Cleared when HasNextLevel:
                    Begin(SelectedLevel + 1);
                    break;
                case AppScreen.Cleared:
                    Game = null;
                    Show(AppScreen.LevelSelect);
                    break;
            }
        }

        /// <summary>面選択から指定の面を始める。範囲外の番号は無視する。</summary>
        public bool SelectLevel(int level)
        {
            if (!_hasFocus || Screen != AppScreen.LevelSelect || level < 0 || level >= _levels.Count) { return false; }
            Begin(level);
            return true;
        }

        /// <summary>1つ前の画面へ戻る。遊んでいた面の途中経過は捨てる。</summary>
        public void Back()
        {
            if (!_hasFocus) { return; }
            switch (Screen)
            {
                case AppScreen.LevelSelect:
                    Show(AppScreen.Title);
                    break;
                case AppScreen.Playing:
                case AppScreen.Cleared:
                    Game = null;
                    Show(AppScreen.LevelSelect);
                    break;
            }
        }

        /// <summary>方向キーの押下。プレイ中は移動、面選択ではカーソル移動になる。</summary>
        public void PressDirection(Direction direction, int key = 0) => PressDirection(direction, key, current: true);

        private void PressDirection(Direction direction, int key, bool current)
        {
            if (!_hasFocus || !MoveRules.IsDirection(direction)) { return; }
            var enabled = current && Screen is AppScreen.Playing or AppScreen.LevelSelect;
            if (!_keys[(int)direction].Press(key, enabled)) { return; }
            _repeater.Press(direction);
            Navigate(direction);
        }

        public void ReleaseDirection(Direction direction, int key = 0)
        {
            if (!_hasFocus || !MoveRules.IsDirection(direction)) { return; }
            if (_keys[(int)direction].Release(key)) { _repeater.Release(direction); }
        }

        /// <summary>受信順に入力を適用し、長押しのリピートを最大 1 手進める。</summary>
        public void Tick(float deltaSeconds)
        {
            if (!_hasFocus) { return; }
            try
            {
                foreach (var intent in _pending)
                {
                    var current = intent.Version == ScreenVersion;
                    // 同じフォーカス区間なら、旧画面の押下も物理状態に記録し、解放も対応するキーに届ける。
                    if (intent.Kind == IntentKind.Press) { PressDirection(intent.Direction, intent.Key, current); }
                    else if (intent.Kind == IntentKind.Release) { ReleaseDirection(intent.Direction, intent.Key); }
                    else if (current) { Apply(intent.Kind, intent.Level); }
                }
            }
            finally { _pending.Clear(); }

            var direction = _repeater.Tick(deltaSeconds);
            if (direction != null) { Navigate(direction.Value); }
        }

        private void Apply(IntentKind kind, int level)
        {
            switch (kind)
            {
                case IntentKind.Undo: Undo(); break;
                case IntentKind.Restart: Restart(); break;
                case IntentKind.Submit: Submit(); break;
                case IntentKind.Back: Back(); break;
                case IntentKind.Select: SelectLevel(level); break;
                case IntentKind.Quit when Screen == AppScreen.Title: _events |= FlowEvents.QuitRequested; break;
            }
        }

        public MoveResult Move(Direction direction)
        {
            if (!_hasFocus || Screen != AppScreen.Playing) { return MoveResult.Rejected; }
            var result = Game!.Move(direction);
            if (result == MoveResult.Rejected) { return result; }

            _events |= FlowEvents.Moved;
            var record = Game.LastRecord!;
            if (record.IsPush) { _events |= FlowEvents.Pushed; }
            if (record.BoxTo is Cell boxTo && Game.Map.IsGoal(boxTo)) { _events |= FlowEvents.BoxPlaced; }
            if (result == MoveResult.Cleared)
            {
                _events |= FlowEvents.Cleared;
                Records.Record(SelectedLevel, Game.MoveCount);
                Show(AppScreen.Cleared);
            }

            return result;
        }

        public bool Undo()
        {
            if (!_hasFocus || Screen != AppScreen.Playing || !Game!.Undo()) { return false; }
            _events |= FlowEvents.Undone;
            return true;
        }

        /// <summary>今の面を初期盤面へ戻す。クリア後はもう一度遊ぶ操作になる。</summary>
        public bool Restart()
        {
            if (!_hasFocus || (Screen != AppScreen.Playing && Screen != AppScreen.Cleared)) { return false; }
            Game!.Restart();
            Show(AppScreen.Playing);
            _events |= FlowEvents.Restarted;
            return true;
        }

        /// <summary>フォーカスを失っている間は操作を受け付けず、長押しも解除する。</summary>
        public void SetFocus(bool focus)
        {
            if (_hasFocus == focus) { return; }
            _hasFocus = focus;
            if (focus) { return; }
            _pending.Clear();
            _repeater.Clear();
            for (var i = 0; i < _keys.Length; i++) { _keys[i].Reset(); }
        }

        /// <summary>前回の呼び出し以降に起きた出来事を取り出す。</summary>
        public FlowEvents TakeEvents()
        {
            var events = _events;
            _events = FlowEvents.None;
            return events;
        }

        private void Navigate(Direction direction)
        {
            if (Screen == AppScreen.Playing) { Move(direction); }
            else if (Screen == AppScreen.LevelSelect) { MoveCursor(direction); }
        }

        private void MoveCursor(Direction direction)
        {
            var next = direction switch
            {
                Direction.Left when SelectedLevel % SelectColumns > 0 => SelectedLevel - 1,
                Direction.Right when SelectedLevel % SelectColumns < SelectColumns - 1 => SelectedLevel + 1,
                Direction.Up => SelectedLevel - SelectColumns,
                Direction.Down => SelectedLevel + SelectColumns,
                _ => SelectedLevel,
            };
            if (next < 0 || next >= _levels.Count || next == SelectedLevel) { return; }
            SelectedLevel = next;
            _events |= FlowEvents.CursorMoved;
        }

        private void Begin(int level)
        {
            SelectedLevel = level;
            Game = new SokobanGame(_levels[level]);
            Show(AppScreen.Playing);
            _events = FlowEvents.None;
        }

        // 同じ面のやり直しも新しい盤面。通常の移動や Undo では版を進めない。
        private void Show(AppScreen screen)
        {
            ScreenVersion++;
            _repeater.Clear();
            for (var i = 0; i < _keys.Length; i++) { _keys[i].Invalidate(); }
            Screen = screen;
        }
    }
}
