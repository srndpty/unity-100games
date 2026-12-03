using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役（監督）：時刻付きの指示の列を、人と同じ入力（道具のキー・マウスのドラッグ・優先度表のクリック）に直して Flow へ送り、
    /// 実行された命令を Flow の記録（<see cref="ColonyFlow.Log"/>）で 1 つずつ照合する（048・059・060・067）。
    /// 受理・拒否・取り違え・届かずを数え分け、届かなかった命令は送り直す（上限あり）。最初の指示は時間を止めて出し、出し終えたら動かす。
    /// 優先度の指示は目標の値まで 1 段ずつクリックし、クリックごとに照合する。
    /// 数は全て試合ごと（新しい試合を見つけたら 0 から数え直す、023）。「処理し終えた」と「全て狙いどおりだった」は別に持つ（067）。
    /// 時間を動かせない・指示を残したまま試合が終わった、のように残りの指示を出せなくなったら、終端の失敗（<see cref="Failed"/>）にして終える。
    /// </summary>
    public sealed class Overseer
    {
        private const int MaxRetries = 3;

        private readonly IReadOnlyList<TimedOrder> _plan;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failureView;
        private int _pending = -1;
        private ColonyCommand _expected;
        private int _retries;
        private int _serial = -1;
        private bool _resumeSettled;
        private int _resumeTries;

        public Overseer(IReadOnlyList<TimedOrder> plan)
        {
            _plan = plan ?? throw new ArgumentNullException(nameof(plan));
            _failureView = _failures.AsReadOnly();
        }

        /// <summary>処理し終えた指示の数（受理・拒否・取り違え・送り直しの上限で諦めた、のどれでも 1 つ進む）。</summary>
        public int Processed { get; private set; }

        /// <summary>狙いどおりの命令が実行されて受理されたと確かめた数（優先度はクリックごとに数える）。</summary>
        public int Accepted { get; private set; }

        public int Rejected { get; private set; }
        public int Mismatched { get; private set; }

        /// <summary>記録に届かなかった回数（送り直した回数を含む）。</summary>
        public int Lost { get; private set; }

        /// <summary>時間が動いたことを確かめた。</summary>
        public bool Resumed { get; private set; }

        /// <summary>残りの指示を出せなくなって打ち切った（理由は <see cref="Failures"/>）。</summary>
        public bool Failed { get; private set; }

        /// <summary>出せずに打ち切った指示の数。</summary>
        public int Abandoned { get; private set; }

        /// <summary>全ての指示を処理し時間を動かす操作も済んだ、または打ち切った（成否は問わない）。</summary>
        public bool Finished => Failed || (Processed == _plan.Count && _pending < 0 && _resumeSettled);

        /// <summary>打ち切らずに処理し終えて、全ての命令が狙いどおりに受理され、時間も動いた。</summary>
        public bool Succeeded => Finished && !Failed && Rejected == 0 && Mismatched == 0 && _failures.Count == 0 && Resumed;

        /// <summary>照合に失敗した命令の理由（書き換えられない窓口、066）。</summary>
        public IReadOnlyList<string> Failures => _failureView;

        /// <summary>
        /// 1 回の判断：前に送った命令を照合し、次の命令の入力を Flow にためる（Flow が当てはめるのは次の <see cref="ColonyFlow.Advance"/> か
        /// <see cref="ColonyFlow.FlushIntents"/>）。試合中でなければ何もしない。
        /// </summary>
        public void Act(ColonyFlow flow, double time = double.NaN)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            // 指示を残したまま試合が終わった（結果の画面へ移った後でも気づけるよう、画面より先に見る）
            if (flow.Run != null && flow.Run.Finished && _serial == flow.Serial && !Finished)
            {
                Abandon($"試合が終わった（{flow.Run.Result}、Tick {flow.Run.Tick}）");
                return;
            }

            if (flow.Screen != FlowScreen.Playing || flow.Run == null) { return; }
            if (_serial != flow.Serial)
            {
                _serial = flow.Serial;
                _pending = -1;
                _retries = 0;
                Resumed = false;
                _resumeSettled = false;
                _resumeTries = 0;
                Processed = 0;
                Accepted = 0;
                Rejected = 0;
                Mismatched = 0;
                Lost = 0;
                Failed = false;
                Abandoned = 0;
                _failures.Clear();
            }

            if (Failed) { return; }
            if (_pending >= 0) { Verify(flow); }
            if (_pending >= 0) { return; }

            // 最初の指示（Tick 0）を出し終えたら時間を動かす
            var initialDone = Processed == _plan.Count || _plan[Processed].Tick > 0;
            if (initialDone && !_resumeSettled)
            {
                Resume(flow, time);
                if (!_resumeSettled) { return; }
            }

            if (Processed == _plan.Count || _plan[Processed].Tick > flow.Run.Tick) { return; }
            Send(flow, _plan[Processed].Command, time);
        }

        private void Resume(ColonyFlow flow, double time)
        {
            if (flow.Speed != GameSpeed.Stopped)
            {
                Resumed = true;
                _resumeSettled = true;
                return;
            }

            if (_resumeTries > MaxRetries)
            {
                _resumeSettled = true;
                Abandon("再開できない：Space を送っても時間が動かない");
                return;
            }

            _resumeTries++;
            flow.Enqueue(Intent.Press(InputKey.Stop, time));
        }

        /// <summary>送った命令が記録にあれば照合して進める。なければ送り直す（上限を超えたら諦めて次へ）。</summary>
        private void Verify(ColonyFlow flow)
        {
            var order = _plan[Processed].Command;
            if (flow.Find(_pending) is not { } record || record.Serial != flow.Serial)
            {
                Lost++;
                if (++_retries > MaxRetries)
                {
                    _failures.Add($"届かず：{_expected}");
                    Processed++;
                    _retries = 0;
                }

                _pending = -1;
                return;
            }

            _pending = -1;
            _retries = 0;
            if (record.Command != _expected)
            {
                Mismatched++;
                Processed++;
                _failures.Add($"取り違え：{record.Command}（計画 {_expected}）");
                return;
            }

            if (!record.Outcome.Accepted)
            {
                Rejected++;
                Processed++;
                _failures.Add($"拒否：{_expected} {record.Outcome}");
                return;
            }

            Accepted++;

            // 優先度は目標の値に届くまで同じ指示を続ける
            if (order.Kind == CommandKind.Priority && flow.Run!.ColonistAt(order.Colonist).PriorityOf(order.Job) != order.Value) { return; }
            Processed++;
        }

        /// <summary>残りの指示を出さずに打ち切る（終端の失敗）。送って照合を待つ指示も出せなかったものに数える。</summary>
        private void Abandon(string why)
        {
            Failed = true;
            _pending = -1;
            Abandoned = _plan.Count - Processed;
            _failures.Add($"打ち切り：{why}。未実行 {Abandoned} 件");
        }

        private void Send(ColonyFlow flow, ColonyCommand c, double time)
        {
            var version = flow.PickVersion;
            switch (c.Kind)
            {
                case CommandKind.Priority:
                    {
                        var shown = flow.Run!.ColonistAt(c.Colonist).PriorityOf(c.Job);
                        if (shown == c.Value)
                        {
                            // 既に目標の値（前の試合の操作などで）：送らずに済んだものとして進める
                            Processed++;
                            return;
                        }

                        flow.Enqueue(Intent.PickPriority(c.Colonist, c.Job, shown, PointerButton.Left, version, time));
                        _expected = ColonyCommand.Priority(c.Colonist, c.Job, (shown + 1) % 5);
                        break;
                    }

                case CommandKind.Cancel:
                    flow.Enqueue(Intent.DragBegin(c.A, PointerButton.Right, version, time));
                    flow.Enqueue(Intent.DragEnd(c.B, PointerButton.Right, version, time));
                    _expected = c;
                    break;
                default:
                    {
                        var tool = c.Kind == CommandKind.Chop ? ToolKind.Chop : (ToolKind)c.Structure;
                        if (flow.Tool != tool) { flow.Enqueue(Intent.Press(ToolKey(tool), time)); }
                        flow.Enqueue(Intent.DragBegin(c.A, PointerButton.Left, version, time));
                        flow.Enqueue(Intent.DragEnd(c.B, PointerButton.Left, version, time));
                        _expected = c;
                        break;
                    }
            }

            _pending = flow.Executed + 1;
        }

        public static InputKey ToolKey(ToolKind tool) => tool == ToolKind.Chop ? InputKey.ToolChop : InputKey.Tool1 + ((int)tool - 1);
    }
}
