using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役（世話役）：<see cref="CarePlan"/> の命令を、人と同じ入力（住人のクリック → 家具のクリック、キューの行の ×）に直して Flow へ送る。
    /// 送った命令は Flow の記録（<see cref="LifeFlow.Log"/>）で、狙った命令そのものが受理されたかを照合する（048・067・069）。
    /// 照合は試合の画面でなくても行い（最後の Tick の命令は結果の画面に移った後に照合する）、試合を終えたら <see cref="Finish"/> で残りを照合する（071）。
    /// 1 つの命令を照合し終えるまで次の命令を送らない。数は全て試合ごと（新しい試合を見つけたら 0 から数え直す、023）。
    /// </summary>
    public sealed class Caretaker
    {
        private readonly List<string> _failures = new();
        private int _pending = -1;
        private LifeCommand _expected;
        private int _serial = -1;
        private bool _resumeSent;

        public Caretaker()
        {
            Failures = new ReadOnlyCollection<string>(_failures);
        }

        /// <summary>時間を動かすときの速さ（Space の後に押すキー。1 倍なら押さない）。</summary>
        public GameSpeed RunSpeed { get; set; } = GameSpeed.Normal;

        public int Accepted { get; private set; }

        public int Rejected { get; private set; }

        public int Mismatched { get; private set; }

        /// <summary>記録に届かなかった命令の数。</summary>
        public int Lost { get; private set; }

        /// <summary>送った命令の照合が終わっていない。</summary>
        public bool Waiting => _pending >= 0;

        /// <summary>時間を動かせたか。</summary>
        public bool Resumed { get; private set; }

        /// <summary>照合に失敗した命令の理由（書き換えられない窓口、066）。</summary>
        public IReadOnlyList<string> Failures { get; }

        /// <summary>全ての命令が狙いどおりに受理され、照合の残りもない。</summary>
        public bool Clean => !Waiting && Rejected == 0 && Mismatched == 0 && Lost == 0 && _failures.Count == 0;

        /// <summary>1 回の判断：前に送った命令を照合し（試合の画面でなくても）、試合中なら次の命令の入力を Flow にためる。</summary>
        public void Act(LifeFlow flow, double time = double.NaN)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Run == null) { return; }
            Sync(flow);
            if (Waiting) { Verify(flow); }
            if (flow.Screen != FlowScreen.Playing || Waiting) { return; }
            Decide(flow, time);
        }

        /// <summary>試合を終えた（または打ち切った）後に呼ぶ：最後に送った命令を照合する（結果の画面に移った後でも、071）。</summary>
        public void Finish(LifeFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Run == null || _serial != flow.Serial || !Waiting) { return; }
            flow.FlushIntents();
            Verify(flow);
        }

        /// <summary>新しい試合を見つけたら、数を 0 から数え直す（023）。</summary>
        private void Sync(LifeFlow flow)
        {
            if (_serial == flow.Serial) { return; }
            _serial = flow.Serial;
            _pending = -1;
            _resumeSent = false;
            Resumed = false;
            Accepted = 0;
            Rejected = 0;
            Mismatched = 0;
            Lost = 0;
            _failures.Clear();
        }

        private void Decide(LifeFlow flow, double time)
        {
            var run = flow.Run!;
            if (!Resumed)
            {
                if (flow.Speed != GameSpeed.Stopped)
                {
                    Resumed = true;
                }
                else if (!_resumeSent)
                {
                    _resumeSent = true;
                    flow.Enqueue(Intent.Press(InputKey.Stop, time));
                    if (RunSpeed == GameSpeed.Fast) { flow.Enqueue(Intent.Press(InputKey.Fast, time)); }
                    if (RunSpeed == GameSpeed.Faster) { flow.Enqueue(Intent.Press(InputKey.Faster, time)); }
                    return;
                }
                else
                {
                    _failures.Add("再開できない：Space を送っても時間が動かない");
                    _resumeSent = false;
                    return;
                }
            }

            for (var r = 0; r < run.ResidentCount; r++)
            {
                if (CarePlan.Next(run, r) is not { } command) { continue; }
                Send(flow, command, time);
                return;
            }
        }

        /// <summary>命令を人と同じ入力にする：住人が選ばれていなければ住人をクリックし、家具（積む）かキューの行の ×（取り消す）をクリックする。</summary>
        private void Send(LifeFlow flow, LifeCommand command, double time)
        {
            var version = flow.PickVersion;
            if (command.Kind == CommandKind.Queue)
            {
                if (flow.Selected != command.Resident) { flow.Enqueue(Intent.Pick(PickTarget.Resident, command.Resident, version, time)); }
                flow.Enqueue(Intent.PickFurniture(command.Value, command.Resident, version, time));
            }
            else
            {
                flow.Enqueue(Intent.PickDequeue(command.Resident, command.Value, version, time));
            }

            _expected = command;
            _pending = flow.Executed + 1;
        }

        /// <summary>
        /// 送った命令が記録にあり、狙った命令そのものが受理されたかを照合する。Flow は次の <see cref="LifeFlow.Advance"/>（または Tick を進める前）でためた入力を全て当てるので、
        /// 次の判断の時点で記録になければ、入力が捨てられた（届かず）。
        /// </summary>
        private void Verify(LifeFlow flow)
        {
            var index = _pending;
            _pending = -1;
            if (flow.Find(index) is not { } record || record.Serial != _serial)
            {
                Lost++;
                _failures.Add($"届かず：{_expected}");
                return;
            }

            if (record.Command != _expected)
            {
                Mismatched++;
                _failures.Add($"取り違え：{record.Command}（計画 {_expected}）");
                return;
            }

            if (!record.Accepted)
            {
                Rejected++;
                _failures.Add($"拒否：{_expected} {record.Refusal}");
                return;
            }

            Accepted++;
        }
    }
}
