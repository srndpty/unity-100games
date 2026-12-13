using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 解答手順を再生する操縦役。遊ぶときと同じくキーの押下・解放を Flow に送り、送った手が
    /// 狙いどおりに当たった（同じ試合・同じ向き・動いた）ことを Flow の記録で 1 手ずつ確かめる。
    /// 撮影・App テスト・ビルド前の検証で共有する。
    /// </summary>
    public sealed class Pilot
    {
        private readonly RuleFlow _flow;
        private readonly string _moves;
        private readonly int _round;
        private readonly List<string> _failures = new();
        private int _sent;
        private int _checked;
        private int _logMark;

        public Pilot(RuleFlow flow, string moves)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _moves = moves ?? throw new ArgumentNullException(nameof(moves));
            if (flow.Screen != FlowScreen.Play || flow.Puzzle == null) { throw new InvalidOperationException("問題を遊ぶ画面で作ります。"); }
            _round = flow.Round;
            _logMark = flow.Log.Count;
            foreach (char c in moves)
            {
                if (!Solver.TryParseLetter(c, out _)) { throw new ArgumentException($"手は U・D・L・R です: {c}", nameof(moves)); }
            }
        }

        public bool Done => _sent >= _moves.Length;

        public int Sent => _sent;

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>まだ照合していない手を照合し、次の手を 1 つ送る（押下と解放を同じ時刻に）。送ったら true。</summary>
        public bool SendNext(double time)
        {
            Verify();
            if (Done) { return false; }
            var key = Solver.FromLetter(_moves[_sent]) switch
            {
                Direction.Up => FlowKey.Up,
                Direction.Down => FlowKey.Down,
                Direction.Left => FlowKey.Left,
                _ => FlowKey.Right,
            };
            _flow.Key(time, key, true);
            _flow.Key(time, key, false);
            _sent++;
            return true;
        }

        /// <summary>
        /// 送った手を全て照合し、勝ったかを確かめる。最後の手が当たった後（結果の画面に移った後）でも照合する。
        /// 送った数と照合した数が一致し、失敗がなければ true。
        /// </summary>
        public bool Finish()
        {
            Verify();
            if (_checked != _sent) { _failures.Add($"送った {_sent} 手のうち {_checked} 手しか当たっていない"); }
            if (_sent != _moves.Length) { _failures.Add($"手順 {_moves.Length} 手のうち {_sent} 手しか送っていない"); }
            if (_flow.Puzzle?.Status != PuzzleStatus.Won) { _failures.Add("勝っていない"); }
            return _failures.Count == 0;
        }

        private void Verify()
        {
            var log = _flow.Log;
            while (_logMark < log.Count && _checked < _sent)
            {
                var r = log[_logMark++];
                var expected = Solver.FromLetter(_moves[_checked]);
                if (r.Round != _round) { _failures.Add($"{_checked + 1} 手目が別の試合（{r.Round}）に当たった"); }
                else if (r.Op != PuzzleOp.Move || r.Direction != expected) { _failures.Add($"{_checked + 1} 手目が別の操作（{r.Op} {r.Direction}）になった"); }
                else if (!r.Accepted) { _failures.Add($"{_checked + 1} 手目（{_moves[_checked]}）が {r.Result} になった"); }
                _checked++;
            }
        }
    }

    /// <summary>ビルド前の検証：製品の設定で、全ての問をタイトルから操縦役で解いて結果の画面まで進める。</summary>
    public static class Playability
    {
        public static IReadOnlyList<string> Check(LevelBook levels, WordBook words, SolutionBook solutions, FlowSettings settings)
        {
            if (levels == null) { throw new ArgumentNullException(nameof(levels)); }
            if (solutions == null) { throw new ArgumentNullException(nameof(solutions)); }
            var problems = new List<string>();
            string? invalid = settings?.Validate();
            if (invalid != null) { return new[] { invalid }; }

            var flow = new RuleFlow(levels, words, settings!);
            flow.Start(0);
            for (int i = 0; i < levels.Count; i++)
            {
                var prefix = $"問題 {i + 1}";
                Press(flow, FlowKey.Confirm);
                if (flow.Screen != FlowScreen.Select || flow.Cursor != i)
                {
                    problems.Add($"{prefix}: 一覧で未クリアの問題にカーソルがない（{flow.Screen}・{flow.Cursor}）");
                    return problems;
                }

                Press(flow, FlowKey.Confirm);
                var pilot = new Pilot(flow, solutions.Moves[i]);
                while (pilot.SendNext(flow.TimeOf(flow.Tick + 1)))
                {
                    flow.StepOneTick();
                    for (int t = 0; t < settings!.RepeatDelayTicks; t++) { flow.StepOneTick(); }
                }

                for (int t = 0; t <= settings!.WinDelayTicks + 1; t++) { flow.StepOneTick(); }
                if (!pilot.Finish()) { problems.Add($"{prefix}: {string.Join(" / ", pilot.Failures)}"); }
                if (flow.Screen != FlowScreen.Result) { problems.Add($"{prefix}: 結果の画面に移らない（{flow.Screen}）"); return problems; }

                // 結果の画面から一覧へ戻り、次の未クリアの問題を選ぶ。
                Press(flow, FlowKey.Back);
                Press(flow, FlowKey.Back);
            }

            if (flow.ClearedCount != levels.Count) { problems.Add($"クリアの印が {flow.ClearedCount} 問にしか付いていない"); }
            return problems;
        }

        /// <summary>押して離し、1 Tick 進める。</summary>
        public static void Press(RuleFlow flow, FlowKey key)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, key, true);
            flow.Key(t, key, false);
            flow.StepOneTick();
        }
    }
}
