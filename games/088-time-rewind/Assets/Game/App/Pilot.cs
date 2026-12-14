using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 解答の入力の列を再生する操縦役。遊ぶときと同じくキーの押下・解放を Flow に送り、送った 1 Tick ぶんの操作が
    /// 狙いどおりに当たった（同じ問題・同じ種類・同じ入力）ことを Flow の記録で確かめる。撮影・App テスト・ビルド前の検証で共有する。
    /// </summary>
    public sealed class Pilot
    {
        private static readonly FlowKey[] _holdKeys = { FlowKey.Left, FlowKey.Right, FlowKey.Jump, FlowKey.Rewind };

        private readonly RewindFlow _flow;
        private readonly RouteStep[] _steps;
        private readonly int _round;
        private readonly bool[] _holding = new bool[_holdKeys.Length];
        private readonly List<string> _failures = new();

        /// <summary>送った Tick ごとの狙いの入力（照合に使う）。</summary>
        private readonly List<PlayerInput> _targets = new();
        private int _sent;
        private int _checked;
        private int _recordMark;

        public Pilot(RewindFlow flow, RouteScript route)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (route == null) { throw new ArgumentNullException(nameof(route)); }
            if (flow.Screen != FlowScreen.Play || flow.Run == null) { throw new InvalidOperationException("問題を遊ぶ画面で作ります。"); }
            _steps = new List<RouteStep>(route.Ticks()).ToArray();
            _round = flow.Round;
            _recordMark = flow.Records.Count;
        }

        /// <summary>全ての操作を送り終えた。</summary>
        public bool Done => _sent >= _steps.Length;

        public int Sent => _sent;

        public int Total => _steps.Length;

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>
        /// まだ照合していない操作を照合し、次の 1 Tick ぶんの操作を <paramref name="time"/> に送る（押している状態を合わせる）。
        /// 送ったら true。クリアした後は送らない。
        /// </summary>
        public bool SendNext(double time)
        {
            Verify();
            if (Done || _flow.Run?.Status == RunStatus.Cleared) { return false; }
            var step = _steps[_sent];
            if (step.Action == RouteAction.Restart)
            {
                Hold(time, -1, false, false);
                _flow.Key(time, FlowKey.Restart, true);
                _flow.Key(time, FlowKey.Restart, false);
            }
            else
            {
                var rewind = step.Action == RouteAction.Rewind;
                var jump = !rewind && step.Input.Jump;

                // Flow はこの Tick に起きたジャンプの押下を印にして渡すので、キーを押し始めた Tick の狙いには印を付ける。
                _targets.Add(new PlayerInput(step.Input.Horizontal, step.Input.Jump, jump && !_holding[2]));
                Hold(time, rewind ? 0 : step.Input.Horizontal, jump, rewind);
            }

            if (step.Action == RouteAction.Restart) { _targets.Add(PlayerInput.None); }
            _sent++;
            return true;
        }

        /// <summary>押しているキーを全て離す（送り終えた後）。</summary>
        public void Release(double time) => Hold(time, 0, false, false);

        /// <summary>
        /// 送った操作を全て照合し、クリアしたかを確かめる。クリアで残りを送らなかった操作は数えない。
        /// 送った数と照合した数が一致し、失敗がなければ true。
        /// </summary>
        public bool Finish()
        {
            Verify();
            if (_checked != _sent) { _failures.Add($"送った {_sent} Tick のうち {_checked} Tick しか当たっていない"); }
            if (_flow.Run?.Status != RunStatus.Cleared) { _failures.Add($"クリアしていない（{_sent}/{_steps.Length} Tick を送った）"); }
            return _failures.Count == 0;
        }

        private void Hold(double time, int horizontal, bool jump, bool rewind)
        {
            Set(time, 0, horizontal < 0);
            Set(time, 1, horizontal > 0);
            Set(time, 2, jump);
            Set(time, 3, rewind);
        }

        private void Set(double time, int index, bool down)
        {
            if (_holding[index] == down) { return; }
            _holding[index] = down;
            _flow.Key(time, _holdKeys[index], down);
        }

        private void Verify()
        {
            var records = _flow.Records;
            if (_flow.Round != _round)
            {
                if (_checked < _sent) { _failures.Add($"{_checked + 1} Tick 目の前に別の問題が始まった"); }
                _checked = _sent;
                return;
            }

            while (_recordMark < records.Count && _checked < _sent)
            {
                var r = records[_recordMark++];
                var step = _steps[_checked];
                var expected = step.Action switch
                {
                    RouteAction.Restart => TickKind.Restart,
                    RouteAction.Rewind => TickKind.Rewind,
                    _ => TickKind.Forward,
                };
                if (r.Round != _round) { _failures.Add($"{_checked + 1} Tick 目が別の問題（{r.Round}）に当たった"); }
                else if (r.Kind == TickKind.Wait && expected == TickKind.Forward) { _failures.Add($"{_checked + 1} Tick 目は倒れていて進めなかった"); }
                else if (r.Kind != expected) { _failures.Add($"{_checked + 1} Tick 目が {expected} ではなく {r.Kind} になった"); }
                else if (expected == TickKind.Forward && r.Input != _targets[_checked]) { _failures.Add($"{_checked + 1} Tick 目の入力が {r.Input}（狙いは {_targets[_checked]}）"); }

                // やり直しの記録の後には、同じ Tick の進む記録が続く（やり直しは 1 Tick を使う操作として送っている）。
                if (expected == TickKind.Restart && _recordMark < records.Count && records[_recordMark].Tick == r.Tick)
                {
                    _recordMark++;
                }

                _checked++;
            }
        }
    }

    /// <summary>ビルド前の検証：製品の設定で、全ての問をタイトルから操縦役で解き、結果の画面まで進めてログを検算する。</summary>
    public static class Playability
    {
        public static IReadOnlyList<string> Check(LevelBook levels, SolutionBook solutions, RewindConfig config, FlowSettings settings)
        {
            if (levels == null) { throw new ArgumentNullException(nameof(levels)); }
            if (solutions == null) { throw new ArgumentNullException(nameof(solutions)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }
            try { config.Validate(); }
            catch (ArgumentOutOfRangeException e) { return new[] { e.Message }; }
            if (solutions.Routes.Count != levels.Levels.Count) { return new[] { $"解答が {solutions.Routes.Count} 問ぶんで、問題は {levels.Levels.Count} 問です。" }; }

            var problems = new List<string>();
            var flow = new RewindFlow(levels, config, settings);
            flow.Start(0);
            Press(flow, FlowKey.Confirm);
            for (var i = 0; i < levels.Levels.Count; i++)
            {
                var prefix = $"問題 {i + 1}";
                if (flow.Screen != FlowScreen.Select || flow.Cursor != i)
                {
                    problems.Add($"{prefix}: 一覧で未クリアの問題にカーソルがない（{flow.Screen}・{flow.Cursor}）");
                    return problems;
                }

                Press(flow, FlowKey.Confirm);
                if (!Solve(flow, solutions.Routes[i], out var failures))
                {
                    problems.Add($"{prefix}: {string.Join(" / ", failures)}");
                }

                var audit = flow.Audit();
                if (audit == null || !audit.Ok) { problems.Add($"{prefix}: ログの検算が通らない（{audit?.Error}）"); }
                for (var t = 0; t <= settings.WinDelayTicks + 1 && flow.Screen != FlowScreen.Result; t++) { flow.StepOneTick(); }
                if (flow.Screen != FlowScreen.Result) { problems.Add($"{prefix}: 結果の画面に移らない（{flow.Screen}）"); return problems; }

                // 結果の画面から一覧へ戻る（次の未クリアの問題にカーソルが合う）。
                Press(flow, FlowKey.Back);
                Press(flow, FlowKey.Back);
                Press(flow, FlowKey.Confirm);
            }

            if (flow.ClearedCount != levels.Levels.Count) { problems.Add($"クリアの印が {flow.ClearedCount} 問にしか付いていない"); }
            return problems;
        }

        /// <summary>遊ぶ画面で、解答を 1 Tick ずつ送って最後まで再生する。</summary>
        public static bool Solve(RewindFlow flow, RouteScript route, out IReadOnlyList<string> failures)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var pilot = new Pilot(flow, route);
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            pilot.Release(flow.TimeOf(flow.Tick + 1));
            flow.StepOneTick();
            var ok = pilot.Finish();
            failures = pilot.Failures;
            return ok;
        }

        /// <summary>押して離し、1 Tick 進める。</summary>
        public static void Press(RewindFlow flow, FlowKey key)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, key, true);
            flow.Key(t, key, false);
            flow.StepOneTick();
        }
    }
}
