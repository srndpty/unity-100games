using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役（工場長）：配置の命令の列を、人と同じ入力（道具のキー・R・マウスのドラッグ）に直して Flow へ送り、
    /// 実行された命令を Flow の記録（<see cref="FactoryFlow.Log"/>）で 1 つずつ照合する（048・059・060）。
    /// 受理・拒否・取り違え・届かずを数え分け、届かなかった命令は送り直す（上限あり）。時間を止めて組み、組み終えたら動かす。
    /// 動かす操作も、送っただけでなく時間が動いたことを確かめる（届かなければ送り直し、上限を超えたら失敗に数える）。
    /// 数は全て試合ごと（新しい試合を見つけたら 0 から数え直す）。「処理し終えた（<see cref="Finished"/>）」と「全て狙いどおりだった
    /// （<see cref="Succeeded"/>）」は別に持つ。
    /// </summary>
    public sealed class Foreman
    {
        private const int MaxRetries = 3;

        private readonly IReadOnlyList<FactoryCommand> _plan;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failureView;
        private int _pending = -1;
        private int _retries;
        private int _serial = -1;
        private bool _resumed;
        private bool _resumeSettled;
        private int _resumeTries;

        public Foreman(IReadOnlyList<FactoryCommand> plan, bool buildStopped = true)
        {
            _plan = plan ?? throw new ArgumentNullException(nameof(plan));
            BuildStopped = buildStopped;
            _failureView = _failures.AsReadOnly();
        }

        /// <summary>組む間は時間を止める（人が Space で止めて組むのと同じ）。</summary>
        public bool BuildStopped { get; }

        /// <summary>処理し終えた命令の数（受理・拒否・取り違え・送り直しの上限で諦めた、のどれでも 1 つ進む）。</summary>
        public int Processed { get; private set; }

        /// <summary>狙いどおりの命令が実行されて受理されたと確かめた数。</summary>
        public int Accepted { get; private set; }

        public int Rejected { get; private set; }
        public int Mismatched { get; private set; }

        /// <summary>記録に届かなかった回数（送り直した回数を含む）。</summary>
        public int Lost { get; private set; }

        /// <summary>時間が動いたことを確かめた（組む間に止めないなら常に true）。</summary>
        public bool Resumed => !BuildStopped || _resumed;

        /// <summary>全ての命令を処理し、時間を動かす操作も済んだ（動いたか、送り直しの上限で諦めた）。成否は問わない。</summary>
        public bool Finished => Processed == _plan.Count && _pending < 0 && (!BuildStopped || _resumeSettled);

        /// <summary>処理し終えて、全ての命令が狙いどおりに受理され、時間も動いた。</summary>
        public bool Succeeded => Finished && Accepted == _plan.Count && _failures.Count == 0 && Resumed;

        /// <summary>照合に失敗した命令の理由（書き換えられない窓口、066）。</summary>
        public IReadOnlyList<string> Failures => _failureView;

        /// <summary>
        /// 1 回の判断：前に送った命令を照合し、次の命令の入力を Flow にためる（Flow が当てはめるのは次の <see cref="FactoryFlow.Advance"/> か
        /// <see cref="FactoryFlow.FlushIntents"/>）。試合中でなければ何もしない。
        /// </summary>
        public void Act(FactoryFlow flow, double time = double.NaN)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Screen != FlowScreen.Playing || flow.Run == null) { return; }
            if (_serial != flow.Serial)
            {
                // 新しい試合では最初から組み直す（前の試合の途中の状態を持ち越さない、023）
                _serial = flow.Serial;
                _pending = -1;
                _retries = 0;
                _resumed = false;
                _resumeSettled = false;
                _resumeTries = 0;
                Processed = 0;
                Accepted = 0;
                Rejected = 0;
                Mismatched = 0;
                Lost = 0;
                _failures.Clear();
            }

            if (_pending >= 0) { Verify(flow); }
            if (Processed == _plan.Count)
            {
                if (BuildStopped && !_resumeSettled) { Resume(flow, time); }
                return;
            }

            if (BuildStopped && flow.Speed != GameSpeed.Stopped && Processed == 0 && _retries == 0) { flow.Enqueue(Intent.Press(InputKey.Stop, time)); }
            Send(flow, _plan[Processed], time);
        }

        /// <summary>
        /// 時間を動かす：前の判断で送った Space が当たって動いていれば済み。止まったままなら送り直す（上限を超えたら失敗に数えて諦める）。
        /// </summary>
        private void Resume(FactoryFlow flow, double time)
        {
            if (flow.Speed != GameSpeed.Stopped)
            {
                _resumed = true;
                _resumeSettled = true;
                return;
            }

            if (_resumeTries > MaxRetries)
            {
                _failures.Add("再開できない：Space を送っても時間が動かない");
                _resumeSettled = true;
                return;
            }

            _resumeTries++;
            flow.Enqueue(Intent.Press(InputKey.Stop, time));
        }

        /// <summary>送った命令が記録にあれば照合して進める。なければ送り直す（上限を超えたら諦めて次へ）。</summary>
        private void Verify(FactoryFlow flow)
        {
            var expected = _plan[Processed];
            if (flow.Find(_pending) is not { } record || record.Serial != flow.Serial)
            {
                Lost++;
                if (++_retries > MaxRetries)
                {
                    _failures.Add($"届かず：{expected}");
                    Processed++;
                    _retries = 0;
                }

                _pending = -1;
                return;
            }

            _pending = -1;
            _retries = 0;
            Processed++;
            if (record.Command != expected)
            {
                Mismatched++;
                _failures.Add($"取り違え：{record.Command}（計画 {expected}）");
            }
            else if (!record.Outcome.Accepted)
            {
                Rejected++;
                _failures.Add($"拒否：{expected} {record.Outcome}");
            }
            else
            {
                Accepted++;
            }
        }

        private void Send(FactoryFlow flow, FactoryCommand c, double time)
        {
            var version = flow.PickVersion;
            if (c.Kind == CommandKind.Remove)
            {
                flow.Enqueue(Intent.DragBegin(c.A, PointerButton.Right, version, time));
                flow.Enqueue(Intent.DragEnd(c.B, PointerButton.Right, version, time));
            }
            else
            {
                if (flow.Tool != c.Building) { flow.Enqueue(Intent.Press(ToolKey(c.Building), time)); }
                for (var d = flow.PlaceDir; d != c.Dir; d = Dirs.Clockwise(d)) { flow.Enqueue(Intent.Press(InputKey.Rotate, time)); }
                flow.Enqueue(Intent.DragBegin(c.A, PointerButton.Left, version, time));
                flow.Enqueue(Intent.DragEnd(c.Kind == CommandKind.Place ? c.A : c.B, PointerButton.Left, version, time));
            }

            _pending = flow.Executed + 1;
        }

        public static InputKey ToolKey(BuildingKind kind) => kind switch
        {
            BuildingKind.Belt => InputKey.Tool1,
            BuildingKind.Splitter => InputKey.Tool2,
            BuildingKind.Miner => InputKey.Tool3,
            BuildingKind.Smelter => InputKey.Tool4,
            BuildingKind.Assembler => InputKey.Tool5,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}
