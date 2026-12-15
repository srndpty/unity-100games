using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 解答の入力の列を再生する操縦役。遊ぶときと同じくキーの押下・解放を Flow に送り、送った 1 Tick ぶんの操作が
    /// 狙いどおりに当たったことを Flow の記録で確かめる。撮影・App テスト・ビルド前の検証で共有する。
    /// 照合は fail-closed：作った時の部屋の進行（Round）の記録だけを、送った操作と 1 対 1 で、送った時刻が当たる Tick・種類・入力まで比べる。
    /// やり直しは「やり直しの記録」と「同じ Tick の何も押さない進む記録」の対でなければならない。送っていない記録（余分な Tick）・
    /// 別の進行が始まったこと・最後に照合していない記録が残ることは、全て失敗にする。
    /// </summary>
    public sealed class Pilot
    {
        private static readonly FlowKey[] _holdKeys = { FlowKey.Left, FlowKey.Right, FlowKey.Jump };

        private readonly GravityFlow _flow;
        private readonly RouteStep[] _steps;
        private readonly int _round;
        private readonly bool[] _holding = new bool[_holdKeys.Length];
        private readonly List<string> _failures = new();

        /// <summary>送った Tick ごとの狙いの入力と、当たるはずの Tick（照合に使う）。</summary>
        private readonly List<PlayerInput> _targets = new();
        private readonly List<long> _ticks = new();
        private int _sent;
        private int _checked;
        private int _recordMark;
        private bool _roundLost;

        public Pilot(GravityFlow flow, RouteScript route)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (route == null) { throw new ArgumentNullException(nameof(route)); }
            if (flow.Screen != FlowScreen.Play || flow.Run == null) { throw new InvalidOperationException("部屋を遊ぶ画面で作ります。"); }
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
        /// 送ったら true。クリアした後・別の進行になった後は送らない。
        /// </summary>
        public bool SendNext(double time)
        {
            Verify();
            if (Done || _roundLost || _flow.Run?.Status == RunStatus.Cleared) { return false; }
            var tick = _flow.TickAt(time);
            if (_ticks.Count > 0 && tick != _ticks[_ticks.Count - 1] + 1)
            {
                _failures.Add($"{_sent + 1} Tick 目を Tick {tick} に送った（前の操作の次の Tick {_ticks[_ticks.Count - 1] + 1} ではない）");
            }

            var step = _steps[_sent];
            if (step.Restart)
            {
                Hold(time, 0, false);
                Tap(time, FlowKey.Restart);
                _targets.Add(PlayerInput.None);
            }
            else
            {
                var input = step.Input;
                var jump = input.Jump;

                // Flow はこの Tick に起きたジャンプの押下を印にして渡すので、キーを押し始めた Tick の狙いには印を付ける。
                _targets.Add(new PlayerInput(input.Horizontal, jump, jump && !_holding[2], input.Turn));
                Hold(time, input.Horizontal, jump);
                if (input.Turn != Turn.None)
                {
                    Tap(time, input.Turn switch { Turn.Up => FlowKey.Up, Turn.Left => FlowKey.TurnLeft, _ => FlowKey.TurnRight });
                }
            }

            _ticks.Add(tick);
            _sent++;
            return true;
        }

        /// <summary>押しているキーを全て離す（送り終えた後）。</summary>
        public void Release(double time) => Hold(time, 0, false);

        /// <summary>
        /// 送った操作を全て照合し、送った操作でクリアしたかを確かめる。クリアで残りを送らなかった操作は数えない。
        /// 送った数と照合した数が一致し、照合していない記録が残らず、失敗がなければ true。
        /// </summary>
        public bool Finish()
        {
            Verify();
            if (_checked != _sent) { _failures.Add($"送った {_sent} Tick のうち {_checked} Tick しか当たっていない"); }
            if (!_roundLost && _recordMark < _flow.Records.Count)
            {
                var extra = _flow.Records[_recordMark];
                _failures.Add($"送っていない記録が残っている（Tick {extra.Tick} の {extra.Kind} {extra.Input}）");
            }

            if (_flow.Run?.Status != RunStatus.Cleared) { _failures.Add($"クリアしていない（{_sent}/{_steps.Length} Tick を送った）"); }
            return _failures.Count == 0;
        }

        private void Tap(double time, FlowKey key)
        {
            _flow.Key(time, key, true);
            _flow.Key(time, key, false);
        }

        private void Hold(double time, int horizontal, bool jump)
        {
            Set(time, 0, horizontal < 0);
            Set(time, 1, horizontal > 0);
            Set(time, 2, jump);
        }

        private void Set(double time, int index, bool down)
        {
            if (_holding[index] == down) { return; }
            _holding[index] = down;
            _flow.Key(time, _holdKeys[index], down);
        }

        private void Verify()
        {
            if (_roundLost) { return; }
            if (_flow.Round != _round)
            {
                // 別の進行（部屋を始め直した・別の部屋）になったら、何を照合し終えていても失敗にする。そちらでのクリアを成功に数えない。
                _roundLost = true;
                _failures.Add($"{_checked + 1} Tick 目の前に別の部屋の進行（{_flow.Round}）が始まった");
                return;
            }

            var records = _flow.Records;
            while (_recordMark < records.Count && _checked < _sent)
            {
                var r = records[_recordMark];
                var step = _steps[_checked];
                var at = $"{_checked + 1} Tick 目（Tick {_ticks[_checked]}）";
                if (r.Round != _round) { _failures.Add($"{at}が別の進行（{r.Round}）に当たった"); }
                else if (r.Tick != _ticks[_checked]) { _failures.Add($"{at}が Tick {r.Tick} に当たった"); }
                else if (step.Restart)
                {
                    // やり直しは、やり直しの記録と同じ Tick の何も押さない進む記録の対。
                    if (r.Kind != RecordKind.Restart) { _failures.Add($"{at}がやり直しではなく {r.Kind} になった"); }
                    else if (_recordMark + 1 >= records.Count) { return; } // 対の後半はまだ記録されていない（その Tick を進めていない）。
                    else
                    {
                        var next = records[++_recordMark];
                        if (next.Round != _round || next.Tick != r.Tick || next.Kind != RecordKind.Step || next.Input != PlayerInput.None)
                        {
                            _failures.Add($"{at}のやり直しの後が Tick {next.Tick} の {next.Kind} {next.Input}（同じ Tick の何も押さない進む記録ではない）");
                        }
                    }
                }
                else if (r.Kind == RecordKind.Waiting) { _failures.Add($"{at}は倒れていて進めなかった"); }
                else if (r.Kind != RecordKind.Step) { _failures.Add($"{at}が進む操作ではなく {r.Kind} になった"); }
                else if (r.Input != _targets[_checked]) { _failures.Add($"{at}の入力が {r.Input}（狙いは {_targets[_checked]}）"); }

                _recordMark++;
                _checked++;
            }
        }
    }

    /// <summary>ビルド前の検証：製品の設定で、全ての部屋をタイトルから操縦役で解き、結果の画面まで進める。</summary>
    public static class Playability
    {
        public static IReadOnlyList<string> Check(RoomBook rooms, SolutionBook solutions, GravityConfig config, FlowSettings settings)
        {
            if (rooms == null) { throw new ArgumentNullException(nameof(rooms)); }
            if (solutions == null) { throw new ArgumentNullException(nameof(solutions)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }
            try { config.Validate(); }
            catch (ArgumentOutOfRangeException e) { return new[] { e.Message }; }
            if (solutions.Routes.Count != rooms.Count) { return new[] { $"解答が {solutions.Routes.Count} 部屋ぶんで、部屋は {rooms.Count} 部屋です。" }; }

            var problems = new List<string>();
            var flow = new GravityFlow(rooms, config, settings);
            flow.Start(0);
            Press(flow, FlowKey.Confirm);
            for (var i = 0; i < rooms.Count; i++)
            {
                var prefix = $"部屋 {i + 1}";
                if (flow.Screen != FlowScreen.Select || flow.Cursor != i)
                {
                    problems.Add($"{prefix}: 一覧で未クリアの部屋にカーソルがない（{flow.Screen}・{flow.Cursor}）");
                    return problems;
                }

                Press(flow, FlowKey.Confirm);
                if (!Solve(flow, solutions.Routes[i], out var failures))
                {
                    problems.Add($"{prefix}: {string.Join(" / ", failures)}");
                }
                else if (flow.Run!.Turns == 0)
                {
                    problems.Add($"{prefix}: 重力を切り替えずに解けた");
                }

                for (var t = 0; t <= settings.WinDelayTicks + 1 && flow.Screen != FlowScreen.Result; t++) { flow.StepOneTick(); }
                if (flow.Screen != FlowScreen.Result) { problems.Add($"{prefix}: 結果の画面に移らない（{flow.Screen}）"); return problems; }

                // 結果の画面から一覧へ戻り、タイトルを経て入り直す（次の未クリアの部屋にカーソルが合う）。
                Press(flow, FlowKey.Back);
                Press(flow, FlowKey.Back);
                Press(flow, FlowKey.Confirm);
            }

            if (flow.ClearedCount != rooms.Count) { problems.Add($"クリアの印が {flow.ClearedCount} 部屋にしか付いていない"); }
            return problems;
        }

        /// <summary>遊ぶ画面で、解答を 1 Tick ずつ送って最後まで再生する。</summary>
        public static bool Solve(GravityFlow flow, RouteScript route, out IReadOnlyList<string> failures)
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
        public static void Press(GravityFlow flow, FlowKey key)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, key, true);
            flow.Key(t, key, false);
            flow.StepOneTick();
        }
    }
}
