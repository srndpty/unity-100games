using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum PuzzleStatus
    {
        Playing,
        /// <summary>操作できる物がない。Undo とやり直しだけを受け付ける。</summary>
        Stuck,
        /// <summary>勝った。以後の操作は全て拒否する。</summary>
        Won,
    }

    public enum MoveResult
    {
        Moved,
        /// <summary>何も動かなかった。手数も履歴も変えない。</summary>
        Blocked,
        /// <summary>勝った後・行き詰まり中の移動。</summary>
        Refused,
    }

    /// <summary>
    /// 1 問の進行：移動・Undo・やり直し・勝敗。規則は盤から導くので、Undo は盤と、その盤から導いた規則・性質の写しを戻す。
    /// </summary>
    public sealed class Puzzle
    {
        public const int MaxHistory = 4096;

        private readonly List<TurnResult> _history = new();
        private readonly TurnResult _start;
        private TurnResult _current;

        public Puzzle(Level level, WordBook words)
        {
            Level = level ?? throw new ArgumentNullException(nameof(level));
            Words = words ?? throw new ArgumentNullException(nameof(words));
            _start = RuleEngine.Settle(level.Start, words);
            _current = _start;
            LastReport = TurnReport.None;
        }

        public Level Level { get; }
        public WordBook Words { get; }

        public Board Board => _current.Board;
        public RuleSet Rules => _current.Rules;
        public Resolution Resolution => _current.Resolution;

        public PuzzleStatus Status => _current.Outcome switch
        {
            TurnOutcome.Won => PuzzleStatus.Won,
            TurnOutcome.Stuck => PuzzleStatus.Stuck,
            _ => PuzzleStatus.Playing,
        };

        /// <summary>動いた手の数（Undo で減らない）。</summary>
        public int Moves { get; private set; }

        public int Undos { get; private set; }

        /// <summary>戻せる手の数。</summary>
        public int HistoryCount => _history.Count;

        /// <summary>状態が変わるたびに増える（描画の更新の判定用）。</summary>
        public int Version { get; private set; }

        /// <summary>直前の移動で起きたこと。Undo・やり直しの後は空。</summary>
        public TurnReport LastReport { get; private set; }

        /// <summary>直前に状態を変えた操作。</summary>
        public PuzzleAction LastAction { get; private set; }

        public MoveResult Move(Direction direction)
        {
            if (Status != PuzzleStatus.Playing) { return MoveResult.Refused; }

            var next = RuleEngine.Turn(_current, direction, Words);
            if (!next.Report.Moved) { return MoveResult.Blocked; }

            Push(_current);
            _current = next;
            Moves++;
            Changed(PuzzleAction.Move, next.Report);
            return MoveResult.Moved;
        }

        public bool Undo()
        {
            if (Status == PuzzleStatus.Won || _history.Count == 0) { return false; }

            _current = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);
            Undos++;
            Changed(PuzzleAction.Undo, TurnReport.None);
            return true;
        }

        /// <summary>始めの盤に戻す。やり直しも Undo で戻せる。始めの盤のままなら何もしない。</summary>
        public bool Restart()
        {
            if (Status == PuzzleStatus.Won || _current.Board.Equals(_start.Board)) { return false; }

            Push(_current);
            _current = _start;
            Changed(PuzzleAction.Restart, TurnReport.None);
            return true;
        }

        /// <summary>
        /// 以後の動きを決める状態（盤・状態・手数・履歴の盤の並び）のハッシュ。履歴は深さだけでなく中身も混ぜる
        /// （右 → 左と下 → 上は今の盤も深さも同じだが、Undo の行き先が違う）。撮影とテストでだけ呼ぶので、毎回全ての履歴を読む。
        /// </summary>
        public uint Hash()
        {
            var h = new StateHash(_current.Board.Hash());
            h.Mix((int)Status);
            h.Mix(Moves);
            h.Mix(Undos);
            h.Mix(_history.Count);
            foreach (var state in _history) { h.Mix(state.Board.Hash()); }
            h.Mix(Level.Index);
            return h.Value;
        }

        private void Push(TurnResult state)
        {
            if (_history.Count >= MaxHistory) { _history.RemoveAt(0); }
            _history.Add(state);
        }

        private void Changed(PuzzleAction action, TurnReport report)
        {
            LastAction = action;
            LastReport = report;
            Version++;
        }
    }

    public enum PuzzleAction
    {
        None,
        Move,
        Undo,
        Restart,
    }
}
